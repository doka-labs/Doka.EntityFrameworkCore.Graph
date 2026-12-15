namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    /// <summary>Combines each native target, real storage lifetime and productive structural candidate.</summary>
    public static TheoryData<string, bool, string> ComparisonCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    foreach (var strategy in new[] { "discovery", "bidirectional", "prefetch" })
                    {
                        cases.Add(target.Alias, installed, strategy);
                    }
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks actual complete composite native keys, both directions and independently known pairs.</summary>
    [Theory]
    [MemberData(nameof(ComparisonCases))]
    public async Task Structural_NativeStructuralCandidates_MatchReferenceWithoutOwningTheHostCommit(
        string target,
        bool installed,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalled
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        if (installed)
        {
            await SeedInstalledAsync(database, cancellationToken);
        }
        else
        {
            await GraphPathExecutionTests.SeedSimpleAsync(database, "directed", cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        List<ComparisonObservation> reports = [];

        // Act
        if (installed)
        {
            var scope = host
                .Graph<NativeCompositeGraph>()
                .InGraph(new NativeScopeKey(1, 7))
                .Structural();

            foreach (var pair in s_directed)
            {
                reports.Add(
                    await CompareAsync(
                        database,
                        scope,
                        CompositeNode(pair.From),
                        CompositeNode(pair.To),
                        pair.Forward,
                        strategy,
                        cancellationToken));

                reports.Add(
                    await CompareAsync(
                        database,
                        scope,
                        CompositeNode(pair.From),
                        CompositeNode(pair.To),
                        pair.Reverse,
                        strategy,
                        cancellationToken,
                        GraphTraversalDirection.Reverse));
            }
        }
        else
        {
            var scope = host
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural();

            foreach (var pair in s_directed)
            {
                reports.Add(
                    await CompareAsync(
                        database,
                        scope,
                        pair.From,
                        pair.To,
                        pair.Forward,
                        strategy,
                        cancellationToken));

                reports.Add(
                    await CompareAsync(
                        database,
                        scope,
                        pair.From,
                        pair.To,
                        pair.Reverse,
                        strategy,
                        cancellationToken,
                        GraphTraversalDirection.Reverse));
            }
        }

        // Assert
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);

        // WHY: Assert the captured reference and candidate reports in their scenario-list order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < reports.Count; index++)
        {
            var report = reports[index];
            Assert.Equal(report.Expected, report.Before);
            Assert.Equal(report.Expected, report.After);
            Assert.True(report.Reference.IsValid);
            Assert.True(report.Candidate.IsValid);
            Assert.Equal(0, report.Reference.ObservedRetained);
            Assert.Equal(0, report.Candidate.ObservedRetained);
            Assert.Equal(0, report.HostConstructions);
            Assert.Equal(0, report.HostMaterializations);
            Assert.Equal(0, report.OpenReaders);
            Assert.All(report.CandidateCommands, command => Assert.Equal(0, command.OpenReadersAtStart));
        }

        if (strategy == "prefetch")
        {
            Assert.Contains(
                reports,
                report => report.Candidate.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                        .Peak
                    > 0);
        }

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Comparison = strategy,
                    Target = target,
                    Installed = installed,
                    Pairs = reports.Select(report => new
                    {
                        report.Expected,
                        Reference = new
                        {
                            Commands = report.ReferenceCommands.Length,
                            SqlCharacters = report.ReferenceCommands.Sum(c => c.Sql.Length),
                            report.Reference.ObservedPeak,
                            report.Reference.Acquired,
                            report.Reference.Released,
                        },
                        Candidate = new
                        {
                            Commands = report.CandidateCommands.Length,
                            SqlCharacters = report.CandidateCommands.Sum(c => c.Sql.Length),
                            report.Candidate.ObservedPeak,
                            report.Candidate.Acquired,
                            report.Candidate.Released,
                        },
                    }),
                    Scope = "Actual execution, native rows/readers, command volume and shared logical retained state.",
                    Caveat = "Diagnostic counts are not total database/process memory or a universal winner claim.",
                }));
    }

    private static async Task<ComparisonObservation> CompareAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey from,
        TNodeKey to,
        bool expected,
        string strategy,
        CancellationToken cancellationToken,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var firstCounters = new GraphExecutionObservations();
        var secondCounters = new GraphExecutionObservations();
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 10000,
            MaxRetainedSearchStates = 10000,
        };

        var first = scope.WithQueryOptions(
            options with
            {
                Algorithms = new GraphAlgorithmOptions { StructuralObservations = firstCounters },
            });

        var second = scope.WithQueryOptions(
            options with
            {
                Algorithms = GraphComparisonChoices.Structural(strategy, secondCounters),
            });

        bool before;
        bool after;
        NativeCommandObservation[] referenceCommands;
        NativeCommandObservation[] candidateCommands;

        using (database.Probe.Observe())
        {
            var request = first.CreateRequest(GraphStructuralOperation.Reachability, from, to, false, direction);
            before = direction is GraphTraversalDirection.Forward
                ? await first.CanReachAsync(from, to, cancellationToken)
                : await request
                    .Binding
                    .ResolveExecutor()
                    .ReachabilityAsync(request, cancellationToken);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            referenceCommands = database.Probe.Commands.ToArray();
        }

        using (database.Probe.Observe())
        {
            var request = second.CreateRequest(GraphStructuralOperation.Reachability, from, to, false, direction);
            after = direction is GraphTraversalDirection.Forward
                ? await second.CanReachAsync(from, to, cancellationToken)
                : await request
                    .Binding
                    .ResolveExecutor()
                    .ReachabilityAsync(request, cancellationToken);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            candidateCommands = database.Probe.Commands.ToArray();
        }

        return new ComparisonObservation(
            expected,
            before,
            after,
            firstCounters.Capture(),
            secondCounters.Capture(),
            referenceCommands,
            candidateCommands,
            database.Probe.HostConstructions,
            database.Probe.HostMaterializations,
            database.Probe.OpenReaders);
    }

    private sealed record ComparisonObservation(
        bool Expected,
        bool Before,
        bool After,
        GraphExecutionObservations.Snapshot Reference,
        GraphExecutionObservations.Snapshot Candidate,
        NativeCommandObservation[] ReferenceCommands,
        NativeCommandObservation[] CandidateCommands,
        int HostConstructions,
        int HostMaterializations,
        int OpenReaders
    );
}
