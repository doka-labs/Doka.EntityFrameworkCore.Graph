namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests : IDisposable
{
    private static readonly string[] s_parentKeyComponents = ["GraphId", "Id"];
    private readonly List<string> _expectedFailureArtifacts = [];

    /// <summary>Gets SQLite storage modes for the explicitly staged host migration contract.</summary>
    public static TheoryData<string> SqliteTargets
    {
        get
        {
            var data = new TheoryData<string>();
            var targets = GraphMigrationTargets.Selected();

            // WHY: Expand the existing indexed selection without changing another suite's engine selection.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index] is "sqlite" or "sqlite-memory")
                {
                    data.Add(targets[index]);
                }
            }

            return data;
        }
    }

    /// <summary>Removes the artifacts of expected failures after a passed test.</summary>
    public void Dispose()
    {
        // WHY: These exact directories were created for expected, caught failures. Keep them when the test failed,
        // so its evidence survives; remove the expected-probe output only after every assertion has passed.
        // TestState is set once the test has finished, before the test class is disposed.
        if (TestContext.Current.TestState?.Result is not TestResult.Passed)
        {
            return;
        }

        foreach (var directory in _expectedFailureArtifacts)
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Scaffolds and applies host-owned parent keys before any Graph relationship is installed.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_PreparedParentMigration_PreservesDataAndOwnsCompleteKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var prepared = await database.ScaffoldAsync(
            GraphMigrationStage.PreparedParents,
            "PrepareHostParentKeys",
            baseline,
            cancellationToken);

        // Act
        await database.MigrateAsync(prepared, cancellationToken);
        var preparedData = await database.ReadDataAsync(cancellationToken);
        var preparedHistory = await database.ReadHistoryAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        await using var context = database.CreateContext(prepared.Stage, prepared.Assembly);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(data, preparedData);
        Assert.Equal(prepared.MigrationIds, preparedHistory);
        Assert.Contains(
            catalog,
            row => row.Contains(GraphMigrationContext.NodeParentKeyName, StringComparison.Ordinal));

        Assert.Contains(
            catalog,
            row => row.Contains(GraphMigrationContext.EdgeParentKeyName, StringComparison.Ordinal));

        Assert.DoesNotContain(catalog, row => row.Contains("MigrationAdjacency", StringComparison.Ordinal));
        AssertHostParentKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Keeps EF's direct historical rebuild defect visible independently of the staged happy path.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task MigrateAsync_UnstagedScopedForeignKeyUpgrade_ExposesEfSqliteRebuildFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var direct = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "DirectGraph",
            baseline,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(direct, cancellationToken));
        ExpectFailureArtifacts(error);
        var dataAfterFailure = await database.ReadDataAsync(cancellationToken);
        var historyAfterFailure = await database.ReadHistoryAsync(cancellationToken);
        var catalogAfterFailure = await database.ReadCatalogAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<SqliteException>(error);
        Assert.Equal(1, failure.SqliteErrorCode);
        Assert.Contains("foreign key mismatch", failure.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationNodes", failure.Message, StringComparison.Ordinal);
        Assert.Equal(data, dataAfterFailure);
        Assert.Equal(baseline.MigrationIds, historyAfterFailure);
        Assert.Equal(catalog, catalogAfterFailure);
    }

    /// <summary>Preserves host key ownership through the actual compiled snapshot and next scaffold.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task ScaffoldAsync_PreparedParentGraphRescaffold_HasNoChangesOrDuplicatedKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);

        // Act
        var unchanged = await database.ScaffoldAsync(
            current.Stage,
            "UnchangedPreparedGraph",
            current,
            cancellationToken);

        await using var context = database.CreateContext(unchanged.Stage, unchanged.Assembly);
        var migration = unchanged.GetMigration(context, unchanged.MigrationIds.Count - 1);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        AssertHostParentKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Rejects a cross-graph reference at the physical database boundary after the staged upgrade.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteTargets))]
    public async Task SaveChangesAsync_PreparedParentGraphForeignKey_RejectsCrossGraphEndpoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);

        // WHY: The historical scalar context bypasses Graph write validation to exercise the actual FK,
        // which must reject an endpoint from graph one even though its node ID exists globally.
        await using var context = database.CreateContext(GraphMigrationStage.Baseline);
        context.Instances.Add(new GraphMigrationInstance { Id = 2 });
        await context.SaveChangesAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        context.Edges.Add(
            new GraphMigrationEdge
            {
                Id = 40,
                GraphId = 2,
                Source = 10,
                Target = 20,
                Payload = "cross-graph",
            });

        // Act
        var error = await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken));
        var dataAfterRejection = await database.ReadDataAsync(cancellationToken);
        var historyAfterRejection = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        var update = Assert.IsType<DbUpdateException>(error);
        var failure = Assert.IsType<SqliteException>(update.InnerException);
        Assert.Equal(19, failure.SqliteErrorCode);
        Assert.Contains("FOREIGN KEY constraint failed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(data, dataAfterRejection);
        Assert.Equal(current.MigrationIds, historyAfterRejection);
    }

    private static bool IsSqlite(
        GraphMigrationDatabase database
    ) => database.Target is "sqlite" or "sqlite-memory";

    private static void AssertHostParentKeys(
        GraphMigrationContext context
    )
    {
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        foreach (var type in new[] { typeof(GraphMigrationNode), typeof(GraphMigrationEdge) })
        {
            var entity = model.FindEntityType(type);
            Assert.NotNull(entity);
            var key = Assert.Single(entity.GetKeys(), static candidate => !candidate.IsPrimaryKey());
            Assert.Equal(s_parentKeyComponents, key.Properties.Select(property => property.Name));
            Assert.Equal(
                type == typeof(GraphMigrationNode)
                    ? GraphMigrationContext.NodeParentKeyName
                    : GraphMigrationContext.EdgeParentKeyName,
                key.GetName());
        }
    }

    /// <summary>Marks the artifacts of an expected failure for removal once the test has passed.</summary>
    private void ExpectFailureArtifacts(
        Exception? error
    )
    {
        if (error?.Data["GraphMigrationArtifacts"] is string directory)
        {
            _expectedFailureArtifacts.Add(directory);
        }
    }
}
