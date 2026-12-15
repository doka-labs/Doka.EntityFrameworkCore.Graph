namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>Both pair paths and transitive result sets consume maintained native arcs.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_MaintainedAdjacency_IsConsumedByPairAndSetReads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var seed = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            seed,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        var probe = new Reads();
        await using var host = database.CreateContext<ProviderContext>(options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(probe)
                .Options));

        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        // Act
        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        var pairCommands = probe.Commands.ToArray();
        probe.Commands.Clear();
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var setCommands = probe.Commands.ToArray();

        // Assert
        Assert.Equal(new long[] { 11, 12 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Equal(
            new long[] { 2, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Contains(pairCommands, UsesOriginalAndArcs);
        Assert.Contains(setCommands, UsesOriginalAndArcs);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
