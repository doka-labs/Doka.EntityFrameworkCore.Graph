namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Compares wide/deep discovery and asymmetric pair frontiers on actual native storage.</summary>
    [Theory]
    [MemberData(nameof(ComparisonCases))]
    public async Task Structural_WideAndDeepCandidates_PreserveCompleteNativePairProofs(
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

        await SeedLargeAsync(database, installed, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        List<ComparisonObservation> reports = [];
        var hops = -1;
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 10000,
            MaxRetainedSearchStates = 10000,
            Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true },
        };

        // Act
        if (installed)
        {
            var graph = host
                .Graph<NativeCompositeGraph>()
                .InGraph(new NativeScopeKey(1, 7))
                .Structural();

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    CompositeNode(1),
                    CompositeNode(LastDeepNode),
                    true,
                    strategy,
                    cancellationToken));

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    CompositeNode(1),
                    CompositeNode(9999),
                    false,
                    strategy,
                    cancellationToken));

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    CompositeNode(LastDeepNode),
                    CompositeNode(MergeNode),
                    true,
                    strategy,
                    cancellationToken));

            if (strategy == "bidirectional")
            {
                hops = (await graph
                    .WithQueryOptions(options)
                    .PathsBetween(CompositeNode(1), CompositeNode(LastDeepNode))
                    .ShortestAsync(cancellationToken)).Path!.Count;
            }
        }
        else
        {
            var graph = host
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural();

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    1L,
                    LastDeepNode,
                    true,
                    strategy,
                    cancellationToken));

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    1L,
                    9999L,
                    false,
                    strategy,
                    cancellationToken));

            reports.Add(
                await CompareAsync(
                    database,
                    graph,
                    LastDeepNode,
                    MergeNode,
                    true,
                    strategy,
                    cancellationToken));

            if (strategy == "bidirectional")
            {
                hops = (await graph
                    .WithQueryOptions(options)
                    .PathsBetween(1L, LastDeepNode)
                    .ShortestAsync(cancellationToken)).Path!.Count;
            }
        }

        // Assert
        // WHY: Assert native pair-proof reports in their captured scenario-list order.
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
        }

        if (strategy == "bidirectional")
        {
            Assert.Equal(66, hops);
        }

        if (strategy == "prefetch")
        {
            Assert.Contains(
                reports,
                report => report.Candidate.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                        .Peak
                    > 0);
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Comparison = strategy,
                    Profile = "wide-deep",
                    Target = target,
                    Installed = installed,
                    Nodes = 259,
                    Originals = 262,
                    MinimumHops = 66,
                    Pairs = reports.Select(report => new
                    {
                        report.Expected,
                        Reference = new
                        {
                            Commands = report.ReferenceCommands.Length,
                            report.Reference.ObservedPeak,
                            report.Reference.Acquired,
                            report.Reference.Released,
                        },
                        Candidate = new
                        {
                            Commands = report.CandidateCommands.Length,
                            report.Candidate.ObservedPeak,
                            report.Candidate.Acquired,
                            report.Candidate.Released,
                        },
                    }),
                }));
    }
}
