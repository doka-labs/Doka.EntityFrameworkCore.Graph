namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Composes Graph and optional adapters in both public registration orders.</summary>
public sealed class GraphSafeMigrationLifecycleTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Uses shared native servers with an isolated database per lifecycle.</summary>
    public GraphSafeMigrationLifecycleTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both registration orders for each explicitly selected engine.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> Targets => TargetRows(GraphMigrationTargets.Selected());

    private static IEnumerable<TheoryDataRow<string, bool>> TargetRows(
        IReadOnlyList<string> targets
    )
    {
        // WHY: Capture target selection at property access, then emit both variants lazily in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            yield return new TheoryDataRow<string, bool>(targets[index], false);
            yield return new TheoryDataRow<string, bool>(targets[index], true);
        }
    }

    /// <summary>Preserves populated Host rows while adding, retiring and reapplying the private Graph schema.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_PopulatedUpgradeDownAndReapply_PreserveData(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(
            target,
            cancellationToken,
            options => GraphSafeMigrationServices.ConfigureOptions(options, target),
            GraphSafeMigrationServices.ConfigureDesignServices,
            configureBeforeGraph);

        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.Baseline,
            "SafeHostBaseline",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var baselineCatalog = await database.ReadCatalogAsync(cancellationToken);
        var upgrade = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "SafeGraphUpgrade",
            baseline,
            cancellationToken);

        // Act
        await database.MigrateAsync(upgrade, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(upgrade, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(upgrade, cancellationToken);
        var upgradedData = await database.ReadDataAsync(cancellationToken);
        var upgradedHistory = await database.ReadHistoryAsync(cancellationToken);
        var upgradedCatalog = await database.ReadCatalogAsync(cancellationToken);
        await database.MigrateAsync(upgrade, cancellationToken, baseline.MigrationIds[0]);
        var downgradedData = await database.ReadDataAsync(cancellationToken);
        var downgradedHistory = await database.ReadHistoryAsync(cancellationToken);
        var downgradedCatalog = await database.ReadCatalogAsync(cancellationToken);
        await database.MigrateAsync(upgrade, cancellationToken);
        var reappliedReached = await database.RebuildGraphAndReadAsync(upgrade, cancellationToken);
        var reappliedDerived = await database.ReadDerivedCountsAsync(upgrade, cancellationToken);
        var reappliedData = await database.ReadDataAsync(cancellationToken);
        var reappliedHistory = await database.ReadHistoryAsync(cancellationToken);
        var reappliedCatalog = await database.ReadCatalogAsync(cancellationToken);
        await using var context = database.CreateContext(GraphMigrationStage.Current, upgrade.Assembly);
        var upgradeOperations = upgrade.GetMigration(context, 1)
            .UpOperations;

        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(1L, reached);
        Assert.Equal(1L, reappliedReached);
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(derived, reappliedDerived);
        Assert.NotEmpty(dataBefore);
        Assert.Equal(dataBefore, upgradedData);
        Assert.Equal(dataBefore, downgradedData);
        Assert.Equal(dataBefore, reappliedData);
        Assert.Equal(upgrade.MigrationIds, upgradedHistory);
        Assert.Equal(baseline.MigrationIds, downgradedHistory);
        Assert.Equal(upgrade.MigrationIds, reappliedHistory);
        Assert.Equal(baselineCatalog, downgradedCatalog);
        Assert.Equal(upgradedCatalog, reappliedCatalog);
        Assert.NotEqual(baselineCatalog, upgradedCatalog);
        Assert.Contains(upgradeOperations, operation => operation is SafeMigrationOperation);
        Assert.False(hasPendingModelChanges);
    }
}
