namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    /// <summary>
    /// A preview is observational; an explicit rebuild preserves original data and valid derived state.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ValidateAsync_ValidationPreviewAnd_RebuildRemainSeparateExplicitOperations(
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

        var maintenance = ProviderSeed
            .Scope(host)
            .Maintenance();

        var before = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Act
        var report = await maintenance.ValidateAsync(
            new GraphValidationOptions { MaximumFindings = 0 },
            cancellationToken);

        var plan = await maintenance.PlanRebuildAsync(GraphRebuildMode.WritePaused, cancellationToken);
        var afterPreview = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        await maintenance.RebuildAsync(cancellationToken);
        var rebuilt = await maintenance.ValidateAsync(cancellationToken);
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var afterRebuild = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(report.IsValid);
        Assert.Equal(GraphValidationAreas.AllConfigured, report.ValidatedAreas);
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.NotEmpty(plan.Targets);
        Assert.Equal(6L, plan.NodeCount.Value);
        Assert.Equal(2L, plan.EdgeCount.Value);
        Assert.Equal(before, afterPreview);
        Assert.Equal(before, afterRebuild);
        Assert.True(rebuilt.IsValid);
        Assert.Equal(
            new long[] { 2, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
