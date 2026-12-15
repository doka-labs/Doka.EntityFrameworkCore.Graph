namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationGroupTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_ControlledCycle_ReturnsTypedReceiptAndBothEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            false,
            false,
            cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        var capture = writer
            .WithDirectChanges()
            .WithReachabilityDelta(delta);

        GraphEffectSet<GraphReachabilityChange<long, long>>? borrowed = null;
        List<GraphReachabilityChange<long, long>> added = [];
        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>> direct = [];

        // Act
        var receipt = await capture.AddEdgeAsync(
            2L,
            1L,
            async (effects, readCancellationToken) =>
            {
                borrowed = effects.Reachability!.Added;
                added = await borrowed.ToListAsync(readCancellationToken);
                direct = await effects.DirectEdges!.ToListAsync(readCancellationToken);
            },
            cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<long>(2L, 1L, EdgeKind.Directed), receipt.Edge.Key);
        Assert.Equal(
            receipt.Edge,
            Assert.Single(direct)
                .Edge);

        Assert.Equal(
            [(1L, 1L), (2L, 1L), (2L, 2L)],
            added
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order());

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveEdgeAsync_ConsumerFailure_RollsBackTheControlledWrite(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            false,
            false,
            cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var capture = writer.WithReachabilityDelta(
            writer
                .ReachabilityDelta()
                .Structural());

        var rejected = new InvalidOperationException("The consumer did not accept the delta.");
        long removed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => capture.RemoveEdgeAsync(
            1L,
            2L,
            async (effects, readCancellationToken) =>
            {
                removed = await effects.Reachability!.Removed.LongCountAsync(readCancellationToken);

                throw rejected;
            },
            cancellationToken));

        var stored = await host
            .Set<NativeEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Same(rejected, failure);
        Assert.Equal(1L, removed);
        Assert.Equal((1L, 2L), (stored.FromId, stored.ToId));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
