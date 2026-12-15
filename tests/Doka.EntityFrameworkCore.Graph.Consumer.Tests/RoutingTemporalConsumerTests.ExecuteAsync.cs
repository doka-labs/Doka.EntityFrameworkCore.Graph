namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
    /// <summary>
    /// Captures only initial-to-final AsOf reachability and rolls every provisional write back with its Host.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ExecuteAsync_TemporalGroupNetDeltaAndOuterRollback_UseOneExplicitView(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        List<(long Source, long Target)> removed = [];
        long added = -1;
        var delta = writer
            .ReachabilityDelta()
            .AsOf(epoch)
            .Sources(node => node.Key == 1);

        // Act
        await writer
            .WithReachabilityDelta(delta)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(12)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Unbounded, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    var changes = await effects.Reachability.Removed.ToListAsync(callbackCancellationToken);
                    removed = changes
                        .Select(change => (change.Source.Key, change.Target.Key))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToList();
                },
                cancellationToken);

        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var observer = RoutingConsumerSeed.Context(database);
        await using var readTransaction = await observer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var restored = await RoutingConsumerSeed
            .Scope(observer)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, added);
        Assert.Equal((1L, 4L), Assert.Single(removed));
        Assert.Equal(
            2L,
            Assert.Single(unavailable)
                .Key);

        Assert.Equal(
            new long[] { 2, 4 },
            restored
                .Select(node => node.Key)
                .Order());
    }
}
