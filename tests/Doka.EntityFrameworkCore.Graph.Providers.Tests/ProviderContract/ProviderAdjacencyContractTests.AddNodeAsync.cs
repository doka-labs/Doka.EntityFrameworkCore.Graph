namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>Exercises real compact maps, reciprocal arcs and restrict-dependent removal with wide keys.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNodeAsync_WideKeys_PreserveCompactAllocatorsAndUndirectedOrientationLifetimes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<WideContext>(options => new WideContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<WideGraph>()
            .InGraph(1L);

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var writer = graph.Mutations();
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var third = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var undirected = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var directed = Guid.Parse("10000000-0000-0000-0000-000000000002");

        // Act
        await writer.AddNodeAsync(first, cancellationToken);
        await writer.AddNodeAsync(second, cancellationToken);
        await writer.AddNodeAsync(third, cancellationToken);
        await writer.AddNamedEdgeAsync(
            undirected,
            new EdgeInput<Guid>(first, second, EdgeKind.Undirected),
            cancellationToken);

        await writer.AddNamedEdgeAsync(
            directed,
            new EdgeInput<Guid>(second, third, EdgeKind.Directed),
            cancellationToken);

        var before = await graph
            .ReachableFrom(second)
            .ToListAsync(cancellationToken);

        await writer
            .Edge(undirected)
            .RemoveAsync(cancellationToken);

        await writer
            .Node(first)
            .RemoveAsync(cancellationToken);

        var after = await graph
            .ReachableFrom(second)
            .ToListAsync(cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var nodeMap = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "WideAdjacencyCompactNode");

        var originalMap = host
            .Model
            .GetEntityTypes()
            .Single(entity =>
                entity.GetTableName() == "WideAdjacencyCompactOriginal");

        var nodeReferences = await host
            .Set<Dictionary<string, object>>(nodeMap.Name)
            .LongCountAsync(cancellationToken);

        var originalReferences = await host
            .Set<Dictionary<string, object>>(originalMap.Name)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[] { first, third },
            before
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            third,
            Assert.Single(after)
                .Key);

        Assert.True(report.IsValid);
        Assert.Equal(2L, nodeReferences);
        Assert.Equal(1L, originalReferences);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
