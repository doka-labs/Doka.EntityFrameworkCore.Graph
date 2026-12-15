namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Qualifies populated SQLite lifecycle operations that the ordinary EF generator cannot execute.</summary>
public sealed class GraphSafeSqliteMigrationLifecycleTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Receives shared servers and independently owned scenario databases.</summary>
    /// <param name="fixture">The assembly's database owner.</param>
    public GraphSafeSqliteMigrationLifecycleTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both registration orders for each selected SQLite storage mode.</summary>
    public static TheoryData<string, bool> Targets
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = GraphMigrationTargets.Selected();

            // WHY: Keep discovery aligned with the existing indexed target catalog and independent selection.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index] is "sqlite" or "sqlite-memory")
                {
                    data.Add(targets[index], false);
                    data.Add(targets[index], true);
                }
            }

            return data;
        }
    }

    /// <summary>Reverses the populated Graph schema and host preparation to the original host catalog.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    /// <param name="configureBeforeGraph">Whether optional runtime services are registered before Graph.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_Down_PreservesHostRowsAndRestoresBaselineCatalog(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, configureBeforeGraph, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(current, cancellationToken);

        // Act
        await database.MigrateAsync(current, cancellationToken, baseline.MigrationIds[0]);
        var dataAfterDown = await database.ReadDataAsync(cancellationToken);
        var catalogAfterDown = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterDown = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, reached);
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(data, dataAfterDown);
        Assert.Equal(catalog, catalogAfterDown);
        Assert.Equal(baseline.MigrationIds, historyAfterDown);
    }

    /// <summary>Reapplies the same actual chain after a complete Down and restores usable derived storage.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    /// <param name="configureBeforeGraph">Whether optional runtime services are registered before Graph.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_ReapplyAfterDown_RestoresGraphSchemaAndPreservesHostRows(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, configureBeforeGraph, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(current, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        await database.MigrateAsync(current, cancellationToken, baseline.MigrationIds[0]);

        // Act
        await database.MigrateAsync(current, cancellationToken);
        var reappliedReached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var reappliedDerived = await database.ReadDerivedCountsAsync(current, cancellationToken);
        var reappliedData = await database.ReadDataAsync(cancellationToken);
        var reappliedCatalog = await database.ReadCatalogAsync(cancellationToken);
        var reappliedHistory = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, reached);
        Assert.Equal(1L, reappliedReached);
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(derived, reappliedDerived);
        Assert.Equal(data, reappliedData);
        Assert.Equal(catalog, reappliedCatalog);
        Assert.Equal(current.MigrationIds, reappliedHistory);
    }

    /// <summary>Retires populated Graph tables while retaining the host-owned prepared principal keys.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    /// <param name="configureBeforeGraph">Whether optional runtime services are registered before Graph.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_MappingRetirement_DropsOnlyGraphOwnedSchema(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, configureBeforeGraph, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var parents = await database.PrepareHostParentKeysAsync(baseline, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(parents, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(current, cancellationToken);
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
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(data, dataAfterRetirement);
        Assert.Equal(catalog, catalogAfterRetirement);
        Assert.Equal(retired.MigrationIds, historyAfterRetirement);
        AssertPreparedHostKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Reverses only Graph while keeping the explicit host principal keys and their data intact.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    /// <param name="configureBeforeGraph">Whether optional runtime services are registered before Graph.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_GraphDown_PreservesPreparedHostKeysAndData(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, configureBeforeGraph, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var parents = await database.PrepareHostParentKeysAsync(baseline, cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(parents, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(current, cancellationToken);

        // Act
        await database.MigrateAsync(current, cancellationToken, parents.MigrationIds[^1]);
        var dataAfterGraphDown = await database.ReadDataAsync(cancellationToken);
        var catalogAfterGraphDown = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterGraphDown = await database.ReadHistoryAsync(cancellationToken);
        await using var context = database.CreateContext(parents.Stage, parents.Assembly);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(1L, reached);
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(data, dataAfterGraphDown);
        Assert.Equal(catalog, catalogAfterGraphDown);
        Assert.Equal(parents.MigrationIds, historyAfterGraphDown);
        AssertPreparedHostKeys(context);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Removes host keys after actual populated Graph retirement removes their dependents.</summary>
    /// <param name="target">The selected SQLite storage mode.</param>
    /// <param name="configureBeforeGraph">Whether optional runtime services are registered before Graph.</param>

    // WHY: SQLite-only contracts have no applicable rows when only another engine family is selected.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_RetiredGraph_AllowsSeparateHostUnprepareMigration(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, configureBeforeGraph, cancellationToken);
        var baseline = await database.PreparePopulatedBaselineAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await database.PrepareGraphUpgradeAsync(baseline, cancellationToken);
        var reached = await database.RebuildGraphAndReadAsync(current, cancellationToken);
        var derived = await database.ReadDerivedCountsAsync(current, cancellationToken);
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
        var dataAfterUnprepare = await database.ReadDataAsync(cancellationToken);
        var catalogAfterUnprepare = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterUnprepare = await database.ReadHistoryAsync(cancellationToken);
        await using var context = database.CreateContext(unprepared.Stage, unprepared.Assembly);
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(1L, reached);
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(data, dataAfterUnprepare);
        Assert.Equal(catalog, catalogAfterUnprepare);
        Assert.Equal(unprepared.MigrationIds, historyAfterUnprepare);
        Assert.False(hasPendingModelChanges);
    }

    private Task<GraphMigrationDatabase> CreateAsync(
        string target,
        bool configureBeforeGraph,
        CancellationToken cancellationToken
    ) => _fixture.CreateAsync(
        target,
        cancellationToken,
        options => GraphSafeMigrationServices.ConfigureOptions(options, target),
        GraphSafeMigrationServices.ConfigureDesignServices,
        configureBeforeGraph);

    private static void AssertPreparedHostKeys(
        GraphMigrationContext context
    )
    {
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        Type[] hostTypes = [typeof(GraphMigrationNode), typeof(GraphMigrationEdge)];

        foreach (var type in hostTypes)
        {
            var entity = model.FindEntityType(type);
            Assert.NotNull(entity);
            var key = Assert.Single(entity.GetKeys(), static candidate => !candidate.IsPrimaryKey());
            Assert.Equal<string>(["GraphId", "Id"], key.Properties.Select(property => property.Name));
            Assert.Equal(
                type == typeof(GraphMigrationNode)
                    ? GraphMigrationContext.NodeParentKeyName
                    : GraphMigrationContext.EdgeParentKeyName,
                key.GetName());
        }
    }
}
