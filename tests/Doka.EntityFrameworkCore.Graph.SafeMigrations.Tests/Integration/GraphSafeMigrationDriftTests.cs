namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Checks pending Graph-owned schema against independently introduced Host drift.</summary>
public sealed class GraphSafeMigrationDriftTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Uses one shared server per selected engine with isolated populated databases.</summary>
    public GraphSafeMigrationDriftTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the explicitly selected migration targets.</summary>
    public static IEnumerable<TheoryDataRow<string>> Targets => GraphMigrationTargets
        .Selected()
        .Select(static target => new TheoryDataRow<string>(target));

    /// <summary>Rejects a conflicting pending Graph index before recording or executing the upgrade.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AnalyzePendingMigrationsAsync_PendingGraphIndexDrift_BlocksUpgradePreflight(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(
            target,
            cancellationToken,
            options => GraphSafeMigrationServices.ConfigureOptions(options, target),
            GraphSafeMigrationServices.ConfigureDesignServices);

        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.Baseline,
            "SafeDriftHost",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var upgrade = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "SafeDriftGraph",
            baseline,
            cancellationToken);

        await using var context = database.CreateContext(GraphMigrationStage.Current, upgrade.Assembly);
        var operation = upgrade
            .GetMigration(context, 1)
            .UpOperations
            .OfType<SafeMigrationOperation>()
            .First(candidate => candidate.Intent is EnsureIndexIntent
            {
                Definition: { Table: "MigrationEdges", Unique: false },
            });

        var definition = ((EnsureIndexIntent)operation.Intent).Definition;
        await GraphSafeMigrationServices.CreateConflictingIndexAsync(
            context,
            definition,
            nameof(GraphMigrationEdge.Payload),
            cancellationToken);

        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var historyBefore = await database.ReadHistoryAsync(cancellationToken);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzePendingMigrationsAsync(
                context,
                new SafeMigrationRunOptions("graph-pending-index-drift"),
                cancellationToken);

        var catalogAfter = await database.ReadCatalogAsync(cancellationToken);
        var dataAfter = await database.ReadDataAsync(cancellationToken);
        var historyAfter = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        var assessment = Assert.Single(
            report.Assessments,
            candidate => candidate.OperationKind is SafeMigrationOperationKind.EnsureIndex
                && candidate.ObjectName == definition.Name);

        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.False(assessment.PostconditionSatisfied);
        Assert.Equal(catalogBefore, catalogAfter);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(baseline.MigrationIds, historyBefore);
        Assert.Equal(historyBefore, historyAfter);
    }
}
