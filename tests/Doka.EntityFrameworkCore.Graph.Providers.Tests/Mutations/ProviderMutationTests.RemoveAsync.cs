namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>
    /// Rejects restricted node removal, then detaches incident originals and clears remaining relationships.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveAsync_NodeAndInstanceLifecycles_PreserveTheirDistinctExplicitMeanings(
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
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 3, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);

        // Act
        var restricted = await Record.ExceptionAsync(() => writer
            .Node(2)
            .RemoveAsync(cancellationToken));

        var detached = await writer
            .Node(2)
            .DetachAsync(cancellationToken);

        var retained = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var nodes = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        var edges = await ProviderSeed
            .Scope(host)
            .Edges
            .LongCountAsync(cancellationToken);

        var valid = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(restricted);
        Assert.Equal(GraphRemoveOutcome.Removed, detached.Outcome);
        Assert.Equal(
            13L,
            Assert.Single(retained)
                .Id);

        Assert.Equal(new GraphRemoveBatchReceipt(1), cleared);
        Assert.Equal(5L, nodes);
        Assert.Equal(0L, edges);
        Assert.True(valid.IsValid);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
