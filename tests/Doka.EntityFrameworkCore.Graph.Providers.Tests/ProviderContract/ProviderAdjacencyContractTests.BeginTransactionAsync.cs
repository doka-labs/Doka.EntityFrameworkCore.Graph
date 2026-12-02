namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>
    /// Compares the same committed originals through independently mapped maintained and direct paths.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task BeginTransactionAsync_MaintainedAndDirectReferencePaths_ReturnTheSameReachability(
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
            ProviderSeed.Edge(13, 4, 1),
            ProviderSeed.Edge(14, 1, 3));

        var directProbe = new Reads();
        await using var direct = database.CreateContext<DirectContext>(options => new DirectContext(
            new DbContextOptionsBuilder<DirectContext>(options).AddInterceptors(directProbe)
                .Options));

        // Act
        List<NodeReference<long, long>> maintained;

        await using (
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken))
        {
            maintained = await ProviderSeed
                .Scope(host)
                .ReachableFrom(1)
                .ToListAsync(cancellationToken);
        }

        List<NodeReference<long, long>> reference;

        await using (await direct.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken))
        {
            reference = await direct
                .Graph<DirectGraph>()
                .InGraph(1L)
                .ReachableFrom(1)
                .ToListAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(
            new long[] { 2, 3, 4 },
            maintained
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            maintained
                .Select(node => node.Key)
                .Order(),
            reference
                .Select(node => node.Key)
                .Order());

        Assert.DoesNotContain(
            directProbe.Commands,
            sql => sql.Contains("ProviderAdjacency", StringComparison.Ordinal));

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(direct.ChangeTracker.Entries());
    }
}
