using Doka.Graph.Testing;

namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderStructuralComparisonTests
{
    /// <summary>Crosses native 128-row discovery and frontier boundaries with a long cyclic tail.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public Task NativeWideFrontiersAndDeepRoundsPreserveCompleteResults(
        string target,
        bool installed,
        string strategy
    ) => installed
        ? ExerciseWideAsync<PairInstalledContext>(target, true, strategy, TestContext.Current.CancellationToken)
        : ExerciseWideAsync<PairTemporaryContext>(target, false, strategy, TestContext.Current.CancellationToken);

    private async Task ExerciseWideAsync<TContext>(
        string target,
        bool installed,
        string strategy,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        // Arrange
        var localCancellationToken = cancellationToken;
        await using var database = await _fixture.CreateAsync(target, localCancellationToken, initializeSchema: false);
        var cleanup = new PairProbe(database.Target, installed);
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, localCancellationToken);
        var commands = new CandidateCommands();
        await using var host = database.CreateContext<TContext>(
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

        await host.Database.EnsureCreatedAsync(localCancellationToken);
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
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, localCancellationToken);

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural();

        var reference = new GraphExecutionObservations();
        var candidate = new GraphExecutionObservations();
        var algorithms = GraphComparisonChoices.Structural(strategy, candidate);
        commands.Enabled = true;

        // Act
        var referenceNativeStart = native.Capture();
        var before = await graph
            .WithQueryOptions(
                Options(
                    new GraphAlgorithmOptions
                    {
                        StructuralObservations = reference,
                    }))
            .CanReachAsync(Key(1), Key(520), localCancellationToken);

        var referenceNative = native
            .Capture()
            .Since(referenceNativeStart);

        var referenceCommands = commands.Drain();
        var candidateNativeStart = native.Capture();
        var after = await graph
            .WithQueryOptions(Options(algorithms))
            .CanReachAsync(Key(1), Key(520), localCancellationToken);

        var candidateNative = native
            .Capture()
            .Since(candidateNativeStart);

        var candidateCommands = commands.Drain();
        var absence = await graph
            .WithQueryOptions(Options(algorithms with { StructuralObservations = null }))
            .CanReachAsync(Key(1), Key(9999), localCancellationToken);

        var hops = strategy == "bidirectional"
            ? (await graph
                .WithQueryOptions(Options(algorithms with { StructuralObservations = null }))
                .PathsBetween(Key(1), Key(520))
                .ShortestAsync(localCancellationToken)).Path!.Count
            : -1;

        commands.Enabled = false;
        var residue = await cleanup.CountRemainingAsync(
            host.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            localCancellationToken);

        var first = reference.Capture();
        var second = candidate.Capture();

        // Assert
        Assert.True(before);
        Assert.True(after);
        Assert.False(absence);
        Assert.True(first.IsValid);
        Assert.True(second.IsValid);
        Assert.Equal(0, first.ObservedRetained);
        Assert.Equal(0, second.ObservedRetained);
        Assert.Equal(0, residue);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());

        if (strategy == "bidirectional")
        {
            Assert.Equal(22, hops);
        }

        if (strategy == "prefetch")
        {
            Assert.True(
                second.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                    .Peak
                > 0);
        }

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Comparison = strategy,
                    Profile = "wide-deep",
                    Target = target,
                    Installed = installed,
                    Nodes = 183,
                    Originals = 183,
                    MinimumHops = 22,
                    Reference = new
                    {
                        Commands = referenceCommands.Length,
                        first.ObservedPeak,
                        first.Acquired,
                        first.Released,
                        Native = referenceNative,
                    },
                    Candidate = new
                    {
                        Commands = candidateCommands.Length,
                        second.ObservedPeak,
                        second.Acquired,
                        second.Released,
                        Native = candidateNative,
                    },
                }));
    }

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
}
