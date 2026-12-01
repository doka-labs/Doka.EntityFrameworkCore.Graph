namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>Explicit rebuild repairs the derived relation while preserving authoritative Host rows.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildAsync_Explicit_RebuildRepairsMissingArcsWithoutReplacingOriginals(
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

        await RemoveArcAsync(host, 11, cancellationToken);
        var before = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.Label,
            })
            .ToListAsync(cancellationToken);

        // Act
        var receipt = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var after = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.Label,
            })
            .ToListAsync(cancellationToken);

        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(before, after);
        Assert.True(report.IsValid);
        Assert.NotEmpty(receipt.Targets);
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.Equal(new long[] { 11, 12 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
