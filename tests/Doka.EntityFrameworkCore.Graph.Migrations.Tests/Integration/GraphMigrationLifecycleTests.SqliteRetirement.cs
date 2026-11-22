namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    /// <summary>Characterizes ordinary EF's exact rejection of the optional adjacency cycle's Down.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_OrdinarySqliteCyclicDown_RejectsBeforeChangingHostOrPrivateState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var parents = await database.PrepareHostParentKeysAsync(baseline, cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(parents, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var history = await database.ReadHistoryAsync(cancellationToken);
        var privateRows = await database.ReadPrivateRowsAsync(current, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(
            current,
            cancellationToken,
            parents.MigrationIds[^1]));

        // Assert
        Assert.Equal(1L, reached);
        Assert.NotEmpty(privateRows);
        var failure = AssertOrdinarySqliteRetirementFailure(error);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(history, await database.ReadHistoryAsync(cancellationToken));
        Assert.Equal(privateRows, await database.ReadPrivateRowsAsync(current, cancellationToken));
        DeleteExpectedFailureArtifacts(failure);
    }

    /// <summary>Characterizes ordinary EF's forward retirement rejection for the optional adjacency cycle.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_OrdinarySqliteCyclicRetirement_RejectsBeforeChangingHostOrPrivateState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var retired = await database.ScaffoldAsync(
            GraphMigrationStage.RetiredToPreparedParents,
            "RetireGraph",
            current,
            cancellationToken);

        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var history = await database.ReadHistoryAsync(cancellationToken);
        var privateRows = await database.ReadPrivateRowsAsync(current, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(retired, cancellationToken));

        // Assert
        Assert.Equal(1L, reached);
        Assert.NotEmpty(privateRows);
        var failure = AssertOrdinarySqliteRetirementFailure(error);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(history, await database.ReadHistoryAsync(cancellationToken));
        Assert.Equal(privateRows, await database.ReadPrivateRowsAsync(current, cancellationToken));
        DeleteExpectedFailureArtifacts(failure);
    }

    private static NotSupportedException AssertOrdinarySqliteRetirementFailure(
        Exception? error
    )
    {
        // WHY: This is an external-generator boundary, not an alternative successful outcome. Require
        // the exact pinned EF rejection; unrelated migration, database, or cancellation errors still fail.
        var failure = Assert.IsType<NotSupportedException>(error);
        Assert.Equal(
            "SQLite does not support this migration operation ('DropForeignKeyOperation'). "
            + "See https://go.microsoft.com/fwlink/?LinkId=723262 for more information and examples.",
            failure.Message);

        return failure;
    }
}
