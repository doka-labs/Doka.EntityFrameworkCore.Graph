namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    /// <summary>Qualifies ordinary SQLite Down and reapply with proofs and worksets, without adjacency.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_OrdinarySqliteWithoutAdjacency_SupportsDownAndReapply(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var parents = await database.PrepareHostParentKeysAsync(baseline, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var parentCatalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.ScaffoldAsync(
            GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents,
            "AddGraphWithoutAdjacency",
            parents,
            cancellationToken);

        await database.MigrateAsync(current, cancellationToken);
        var reached = await database.ReadGraphTargetCountAsync(current, cancellationToken);
        var currentCatalog = await database.ReadCatalogAsync(cancellationToken);
        await database.MigrateAsync(current, cancellationToken, parents.MigrationIds[^1]);
        var downData = await database.ReadDataAsync(cancellationToken);
        var downCatalog = await database.ReadCatalogAsync(cancellationToken);
        var downHistory = await database.ReadHistoryAsync(cancellationToken);

        // Act
        await database.MigrateAsync(current, cancellationToken);
        var reappliedReached = await database.ReadGraphTargetCountAsync(current, cancellationToken);
        var reappliedData = await database.ReadDataAsync(cancellationToken);
        var reappliedCatalog = await database.ReadCatalogAsync(cancellationToken);
        var reappliedHistory = await database.ReadHistoryAsync(cancellationToken);
        await using var context = database.CreateContext(current.Stage, current.Assembly);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(1L, reached);
        Assert.Equal(1L, reappliedReached);
        Assert.Equal(data, downData);
        Assert.Equal(parentCatalog, downCatalog);
        Assert.Equal(parents.MigrationIds, downHistory);
        Assert.Equal(data, reappliedData);
        Assert.Equal(currentCatalog, reappliedCatalog);
        Assert.Equal(current.MigrationIds, reappliedHistory);
        AssertNonAdjacencyGraphCatalog(currentCatalog);
        AssertHostParentKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Retires ordinary SQLite Graph metadata while preserving the prepared host.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_OrdinarySqliteWithoutAdjacency_SupportsForwardRetirement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var parents = await database.PrepareHostParentKeysAsync(baseline, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var parentCatalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.ScaffoldAsync(
            GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents,
            "AddGraphWithoutAdjacency",
            parents,
            cancellationToken);

        await database.MigrateAsync(current, cancellationToken);
        var reached = await database.ReadGraphTargetCountAsync(current, cancellationToken);
        var currentCatalog = await database.ReadCatalogAsync(cancellationToken);
        var retired = await database.ScaffoldAsync(
            GraphMigrationStage.RetiredToPreparedParents,
            "RetireGraph",
            current,
            cancellationToken);

        // Act
        await database.MigrateAsync(retired, cancellationToken);
        var dataAfterRetirement = await database.ReadDataAsync(cancellationToken);
        var catalogAfterRetirement = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterRetirement = await database.ReadHistoryAsync(cancellationToken);
        await using var context = database.CreateContext(retired.Stage, retired.Assembly);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(1L, reached);
        AssertNonAdjacencyGraphCatalog(currentCatalog);
        Assert.Equal(data, dataAfterRetirement);
        Assert.Equal(parentCatalog, catalogAfterRetirement);
        Assert.Equal(retired.MigrationIds, historyAfterRetirement);
        AssertHostParentKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    private static void AssertNonAdjacencyGraphCatalog(
        string[] catalog
    )
    {
        Assert.Contains(catalog, row => row.Contains("MigrationNodeProofs", StringComparison.Ordinal));
        Assert.Contains(catalog, row => row.Contains("MigrationWork", StringComparison.Ordinal));
        Assert.DoesNotContain(catalog, row => row.Contains("MigrationAdjacency", StringComparison.Ordinal));
    }
}
