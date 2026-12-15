namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVirtualGraphDomainTests
{
    /// <summary>A virtual scope uses the physical family's collation before graph and node participation.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task CompareAsync_VirtualGraph_CoordinateUsesTheObservedPhysicalFamily(
        string target,
        string scope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope(scope, 7));

        // Act
        var native = await CompareAsync(host, database.Target, true, cancellationToken);
        var defaultComparison = await CompareAsync(host, database.Target, false, cancellationToken);
        var present = await graph.ContainsNodeAsync(1L, cancellationToken);
        var nodes = await graph
            .Nodes
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var reached = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var path = await graph
            .PathsBetween(1L, 2L)
            .FindAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native);

        if (!database.Target.IsSqlServer)
        {
            Assert.Equal(0L, defaultComparison);
        }

        Assert.True(present);
        Assert.Equal(new long[] { 1, 2 }, nodes.Order());
        Assert.Equal(2L, Assert.Single(reached));
        Assert.Single(path.Path!);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
