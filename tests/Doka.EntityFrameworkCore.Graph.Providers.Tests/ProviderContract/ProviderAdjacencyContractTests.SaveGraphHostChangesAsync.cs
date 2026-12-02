namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>
    /// A suspended Host instance deletion retires coverage instead of publishing an empty replacement.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_SuspendedMappedInstanceDeletion_RetiresItsNativeScopeAndGenerations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedContext>(options => new MappedContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var instance = new MappedInstance { Id = 1 };
        host.Add(instance);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var scope = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "MappedAdjacencyScope");

        var generations = host
            .Model
            .GetEntityTypes()
            .Single(entity =>
                entity.GetTableName() == "MappedAdjacencyGeneration");

        var beforeScopes = await host
            .Set<Dictionary<string, object>>(scope.Name)
            .LongCountAsync(cancellationToken);

        var beforeGenerations = await host
            .Set<Dictionary<string, object>>(generations.Name)
            .LongCountAsync(cancellationToken);

        host.Remove(instance);

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var remainingScopes = await host
            .Set<Dictionary<string, object>>(scope.Name)
            .LongCountAsync(cancellationToken);

        var remainingGenerations = await host
            .Set<Dictionary<string, object>>(generations.Name)
            .LongCountAsync(cancellationToken);

        var missing = await Record.ExceptionAsync(() => host
            .Graph<MappedGraph>()
            .InGraph(1L)
            .Nodes
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(1L, beforeScopes);
        Assert.Equal(1L, beforeGenerations);
        Assert.Equal(1, saved);
        Assert.Equal(0L, remainingScopes);
        Assert.Equal(0L, remainingGenerations);
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(missing)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
