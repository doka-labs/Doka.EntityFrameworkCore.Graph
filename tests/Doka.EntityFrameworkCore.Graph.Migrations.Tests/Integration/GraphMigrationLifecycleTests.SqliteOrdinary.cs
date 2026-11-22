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

        // Assert
        Assert.Equal(1L, reached);
        Assert.Equal(1L, reappliedReached);
        Assert.Equal(data, downData);
        Assert.Equal(parentCatalog, downCatalog);
        Assert.Equal(parents.MigrationIds, downHistory);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(currentCatalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(current.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        AssertNonAdjacencyGraphCatalog(currentCatalog);
        await using var context = database.CreateContext(current.Stage, current.Assembly);
        AssertHostParentKeys(context);
        Assert.False(context.Database.HasPendingModelChanges());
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

        // Assert
        Assert.Equal(1L, reached);
        AssertNonAdjacencyGraphCatalog(currentCatalog);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(parentCatalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(retired.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        await using var context = database.CreateContext(retired.Stage, retired.Assembly);
        AssertHostParentKeys(context);
        Assert.False(context.Database.HasPendingModelChanges());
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
