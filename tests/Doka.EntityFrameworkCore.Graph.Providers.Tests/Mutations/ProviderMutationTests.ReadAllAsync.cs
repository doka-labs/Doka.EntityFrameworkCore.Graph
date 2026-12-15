namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReadAllAsync_GroupRemoval_OwnsExactPairsAndNamedEdgeAfterCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var delta = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1);

        GraphMutationSnapshot<long, long, long>? snapshot = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, writeCancellationToken) =>
                {
                    await group
                        .Edge(12L)
                        .RemoveAsync(writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    snapshot = await effects.ReadAllAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.Equal(receipt, snapshot.Receipt);
        Assert.Empty(snapshot.Added!);
        var removed = Assert.Single(snapshot.Removed!);

        Assert.Equal(1L, removed.Source.Key);
        Assert.Equal(4L, removed.Target.Key);
        Assert.Equal(
            12L,
            Assert.Single(snapshot.DirectEdges!)
                .Edge.Key);
    }
}
