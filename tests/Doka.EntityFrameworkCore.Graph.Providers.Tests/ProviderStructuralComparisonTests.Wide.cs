namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderStructuralComparisonTests
{
    /// <summary>Crosses native 128-row discovery and frontier boundaries with a long cyclic tail.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_NativeWideFrontiersAndDeepRounds_PreserveCompleteResults(
        string target,
        bool installed,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var comparison = installed
            ? await ArrangeWideAsync<PairInstalledContext>(resources, target, true, strategy, cancellationToken)
            : await ArrangeWideAsync<PairTemporaryContext>(resources, target, false, strategy, cancellationToken);

        // Act
        var observed = await CompareWideAsync(comparison, cancellationToken);
        _output.WriteLine(Report(comparison, observed));

        // Assert
        AssertWide(comparison, observed);
    }

    private async Task<WideComparison> ArrangeWideAsync<TContext>(
        GraphTestResources resources,
        string target,
        bool installed,
        string strategy,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var cleanup = new PairProbe(database.Target, installed);
        var native = resources.Own(await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken));
        var commands = new CandidateCommands();
        var host = database.CreateContext<TContext>(
            options =>
            {
                var observed = new DbContextOptionsBuilder(options).AddInterceptors(commands)
                    .Options;

                PairContext context = installed
                    ? new PairInstalledContext(observed, cleanup)
                    : new PairTemporaryContext(observed, cleanup);

                return (TContext)context;
            },
            sharedConnection: native.Connection);

        resources.Own(host);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new PairInstance { Id = 1 });

        for (var node = 1; node <= 161; node++)
        {
            host.Add(Node(node));
        }

        for (var node = 500; node <= 520; node++)
        {
            host.Add(Node(node));
        }

        host.Add(Node(9999));
        long edgeId = 1;

        for (var node = 2; node <= 161; node++)
        {
            host.Add(Edge(edgeId++, Key(1), Key(node)));
        }

        host.Add(Edge(edgeId++, Key(1), Key(2)));
        host.Add(Edge(edgeId++, Key(161), Key(500)));

        for (var node = 500; node < 520; node++)
        {
            host.Add(Edge(edgeId++, Key(node), Key(node + 1)));
        }

        host.Add(Edge(edgeId, Key(520), Key(500)));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural();

        var reference = new GraphExecutionObservations();
        var candidate = new GraphExecutionObservations();
        var algorithms = GraphComparisonChoices.Structural(strategy, candidate);
        commands.Enabled = true;

        return new WideComparison(
            target,
            installed,
            strategy,
            host,
            cleanup,
            native,
            commands,
            transaction,
            graph,
            reference,
            candidate,
            algorithms);
    }

    /// <summary>Runs the reference and the candidate proof across the wide frontier and the deep cyclic tail.</summary>
    private static async Task<WideObservation> CompareWideAsync(
        WideComparison comparison,
        CancellationToken cancellationToken
    )
    {
        var referenceNativeStart = comparison.Native.Capture();
        var before = await comparison
            .Graph
            .WithQueryOptions(
                Options(
                    new GraphAlgorithmOptions
                    {
                        StructuralObservations = comparison.Reference,
                    }))
            .CanReachAsync(Key(1), Key(520), cancellationToken);

        var referenceNative = comparison
            .Native
            .Capture()
            .Since(referenceNativeStart);

        var referenceCommands = comparison.Commands.Drain();
        var candidateNativeStart = comparison.Native.Capture();
        var after = await comparison
            .Graph
            .WithQueryOptions(Options(comparison.Algorithms))
            .CanReachAsync(Key(1), Key(520), cancellationToken);

        var candidateNative = comparison
            .Native
            .Capture()
            .Since(candidateNativeStart);

        var candidateCommands = comparison.Commands.Drain();
        var absence = await comparison
            .Graph
            .WithQueryOptions(Options(comparison.Algorithms with { StructuralObservations = null }))
            .CanReachAsync(Key(1), Key(9999), cancellationToken);

        var hops = comparison.Strategy == "bidirectional"
            ? (await comparison
                .Graph
                .WithQueryOptions(Options(comparison.Algorithms with { StructuralObservations = null }))
                .PathsBetween(Key(1), Key(520))
                .ShortestAsync(cancellationToken)).Path!.Count
            : -1;

        comparison.Commands.Enabled = false;
        var residue = await comparison.Cleanup.CountRemainingAsync(
            comparison.Host.Database.GetDbConnection(),
            comparison.Transaction.GetDbTransaction(),
            cancellationToken);

        var first = comparison.Reference.Capture();
        var second = comparison.Candidate.Capture();

        return new WideObservation(
            before,
            after,
            absence,
            hops,
            residue,
            first,
            second,
            referenceCommands,
            candidateCommands,
            referenceNative,
            candidateNative);
    }

    private static void AssertWide(
        WideComparison comparison,
        WideObservation observed
    )
    {
        Assert.True(observed.Before);
        Assert.True(observed.After);
        Assert.False(observed.Absence);
        Assert.True(observed.First.IsValid);
        Assert.True(observed.Second.IsValid);
        Assert.Equal(0, observed.First.ObservedRetained);
        Assert.Equal(0, observed.Second.ObservedRetained);
        Assert.Equal(0, observed.Residue);
        Assert.Same(comparison.Transaction, comparison.Host.Database.CurrentTransaction);
        Assert.Empty(comparison.Host.ChangeTracker.Entries());

        if (comparison.Strategy == "bidirectional")
        {
            Assert.Equal(22, observed.Hops);
        }

        if (comparison.Strategy == "prefetch")
        {
            Assert.True(
                observed.Second.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                    .Peak
                > 0);
        }
    }

    private static string Report(
        WideComparison comparison,
        WideObservation observed
    ) => JsonSerializer.Serialize(
        new
        {
            Comparison = comparison.Strategy,
            Profile = "wide-deep",
            comparison.Target,
            comparison.Installed,
            Nodes = 183,
            Originals = 183,
            MinimumHops = 22,
            Reference = new
            {
                Commands = observed.ReferenceTrace.Length,
                observed.First.ObservedPeak,
                observed.First.Acquired,
                observed.First.Released,
                Native = observed.ReferenceNative,
            },
            Candidate = new
            {
                Commands = observed.CandidateTrace.Length,
                observed.Second.ObservedPeak,
                observed.Second.Acquired,
                observed.Second.Released,
                Native = observed.CandidateNative,
            },
        });

    private static string Key(
        int node
    ) => "node-" + node.ToString("D4", CultureInfo.InvariantCulture);

    private static PairNode Node(
        int node
    ) => new()
    {
        Graph = 1,
        StorageId = node,
        Key = Key(node),
    };

    /// <summary>Holds one seeded wide pair graph with its reference and candidate proof configurations.</summary>
    private sealed record WideComparison(
        string Target,
        bool Installed,
        string Strategy,
        PairContext Host,
        PairProbe Cleanup,
        ProviderNativeCommandProbe Native,
        CandidateCommands Commands,
        IDbContextTransaction Transaction,
        GraphScope<long, string, long> Graph,
        GraphExecutionObservations Reference,
        GraphExecutionObservations Candidate,
        GraphAlgorithmOptions Algorithms
    );

    /// <summary>Holds the answers, counters and command traces of one wide comparison run.</summary>
    private sealed record WideObservation(
        bool Before,
        bool After,
        bool Absence,
        int Hops,
        long Residue,
        GraphExecutionObservations.Snapshot First,
        GraphExecutionObservations.Snapshot Second,
        Command[] ReferenceTrace,
        Command[] CandidateTrace,
        ProviderNativeCommandProbe.Sample ReferenceNative,
        ProviderNativeCommandProbe.Sample CandidateNative
    );
}
