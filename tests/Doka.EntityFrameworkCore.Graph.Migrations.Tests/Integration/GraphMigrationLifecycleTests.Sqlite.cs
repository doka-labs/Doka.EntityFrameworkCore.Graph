using Microsoft.Data.Sqlite;

namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    private static readonly string[] s_parentKeyComponents = ["GraphId", "Id"];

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

    /// <summary>Scaffolds and applies host-owned parent keys before any Graph relationship is installed.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task PreparedParentMigrationPreservesDataAndOwnsCompleteKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var prepared = await database.ScaffoldAsync(
            GraphMigrationStage.PreparedParents,
            "PrepareHostParentKeys",
            baseline,
            cancellationToken);

        // Act
        await database.MigrateAsync(prepared, cancellationToken);

        // Assert
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(prepared.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        Assert.Contains(catalog,
            row => row.Contains(
                GraphMigrationContext.NodeParentKeyName,
                StringComparison.Ordinal));

        Assert.Contains(catalog,
            row => row.Contains(
                GraphMigrationContext.EdgeParentKeyName,
                StringComparison.Ordinal));

        Assert.DoesNotContain(catalog, row => row.Contains("MigrationAdjacency", StringComparison.Ordinal));
        using var context = database.CreateContext(prepared.Stage, prepared.Assembly);
        AssertHostParentKeys(context);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Keeps EF's direct historical rebuild defect visible independently of the staged happy path.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task UnstagedScopedForeignKeyUpgradeExposesEfSqliteRebuildFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var direct = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "DirectGraph",
            baseline,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(direct, cancellationToken));

        // Assert
        var failure = Assert.IsType<SqliteException>(error);
        Assert.Equal(1, failure.SqliteErrorCode);
        Assert.Contains("foreign key mismatch", failure.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationNodes", failure.Message, StringComparison.Ordinal);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        DeleteExpectedFailureArtifacts(failure);
    }

    /// <summary>Preserves host key ownership through the actual compiled snapshot and next scaffold.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task PreparedParentGraphRescaffoldHasNoChangesOrDuplicatedKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var current = await PrepareUpgradeAsync(database, baseline, cancellationToken);

        // Act
        var unchanged = await database.ScaffoldAsync(
            current.Stage,
            "UnchangedPreparedGraph",
            current,
            cancellationToken);

        // Assert
        using var context = database.CreateContext(unchanged.Stage, unchanged.Assembly);
        var migration = unchanged.GetMigration(context, unchanged.MigrationIds.Count - 1);
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        AssertHostParentKeys(context);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Reverses only the Graph migration while retaining the host's previously migrated keys.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task GraphDownPreservesPreparedHostKeysAndData(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var parents = await PrepareParentKeysAsync(database, baseline, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await PrepareUpgradeAsync(database, parents, cancellationToken);
        await RebuildAndReadAsync(database, current, cancellationToken);
        var derived = await ReadDerivedCountsAsync(database, current, cancellationToken);

        // Act
        await database.MigrateAsync(current, cancellationToken, parents.MigrationIds[^1]);

        // Assert
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(parents.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        using var context = database.CreateContext(parents.Stage, parents.Assembly);
        AssertHostParentKeys(context);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Rejects a cross-graph reference at the physical database boundary after the staged upgrade.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task PreparedParentGraphForeignKeyRejectsCrossGraphEndpoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var current = await PrepareUpgradeAsync(database, baseline, cancellationToken);

        // WHY: The historical scalar context bypasses Graph write validation to exercise the actual FK,
        // which must reject an endpoint from graph one even though its node ID exists globally.
        await using var context = database.CreateContext(GraphMigrationStage.Baseline);
        context.Instances.Add(new GraphMigrationInstance { Id = 2 });
        await context.SaveChangesAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        context.Edges.Add(new GraphMigrationEdge
        {
            Id = 40,
            GraphId = 2,
            Source = 10,
            Target = 20,
            Payload = "cross-graph",
        });

        // Act
        var error = await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken));

        // Assert
        var update = Assert.IsType<DbUpdateException>(error);
        var failure = Assert.IsType<SqliteException>(update.InnerException);
        Assert.Equal(19, failure.SqliteErrorCode);
        Assert.Contains("FOREIGN KEY constraint failed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(current.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    /// <summary>Removes host preparation after forward Graph retirement has removed its dependents.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task RetiredGraphAllowsSeparateHostUnprepareMigration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await PrepareUpgradeAsync(database, baseline, cancellationToken);
        await RebuildAndReadAsync(database, current, cancellationToken);
        var retired = await database.ScaffoldAsync(
            GraphMigrationStage.RetiredToPreparedParents,
            "RetireGraph",
            current,
            cancellationToken);

        await database.MigrateAsync(retired, cancellationToken);
        var unprepared = await database.ScaffoldAsync(
            GraphMigrationStage.Baseline,
            "RemoveHostParentKeys",
            retired,
            cancellationToken);

        // Act
        await database.MigrateAsync(unprepared, cancellationToken);

        // Assert
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(unprepared.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        using var context = database.CreateContext(unprepared.Stage, unprepared.Assembly);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static async Task<GraphMigrationChain> PrepareParentKeysAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain preceding,
        CancellationToken cancellationToken
    )
    {
        if (!IsSqlite(database)
            || preceding.Stage is not GraphMigrationStage.Baseline)
        {
            return preceding;
        }

        var prepared = await database.ScaffoldAsync(
            GraphMigrationStage.PreparedParents,
            "PrepareHostParentKeys",
            preceding,
            cancellationToken);

        await database.MigrateAsync(prepared, cancellationToken);

        return prepared;
    }

    private static async Task<GraphMigrationChain> ScaffoldUpgradeAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain baseline,
        CancellationToken cancellationToken
    )
    {
        var parents = await PrepareParentKeysAsync(database, baseline, cancellationToken);
        var stage = IsSqlite(database)
            ? GraphMigrationStage.CurrentOnPreparedParents
            : GraphMigrationStage.Current;

        return await database.ScaffoldAsync(stage, "AddGraph", parents, cancellationToken);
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

    private static void DeleteExpectedFailureArtifacts(
        Exception error
    )
    {
        if (error.Data["GraphMigrationArtifacts"] is string directory)
        {
            // WHY: This exact directory was created for this caught failure; retain unexpected failure
            // artifacts, and remove expected-probe output only after its complete assertions have passed.
            Directory.Delete(directory, recursive: true);
        }
    }
}
