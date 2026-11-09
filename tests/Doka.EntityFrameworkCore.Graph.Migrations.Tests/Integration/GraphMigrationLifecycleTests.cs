namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Qualifies actual generated migrations across the host and optional Graph schema lifetime.</summary>
public sealed partial class GraphMigrationLifecycleTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Receives the existing shared-engine fixture wrapper.</summary>
    /// <param name="fixture">The running assembly's database owner.</param>
    public GraphMigrationLifecycleTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the explicitly selected migration targets.</summary>
    public static TheoryData<string> Targets => SelectedTargets(nativeOnly: false);

    /// <summary>Gets server targets whose ordinary index creation rejects a conflicting existing name.</summary>
    public static TheoryData<string> NativeTargets => SelectedTargets(nativeOnly: true);

    private static TheoryData<string> SelectedTargets(
        bool nativeOnly
    )
    {
        var data = new TheoryData<string>();
        var targets = GraphMigrationTargets.Selected();

        // WHY: Preserve discovery order while selecting from the existing indexed target list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];

            if (!nativeOnly
                || target is not ("sqlite" or "sqlite-memory"))
            {
                data.Add(target);
            }
        }

        return data;
    }

    /// <summary>Installs the complete Graph schema through an actual initial scaffolded migration.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InitialMigrationInstallsActualGraphTablesIndexesAndHistory(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(GraphMigrationStage.Current, "InitialGraph", null, cancellationToken);

        // Act
        await database.MigrateAsync(chain, cancellationToken);

        // Assert
        await AssertCurrentSchemaAsync(database, chain, cancellationToken);
        Assert.Equal(chain.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    /// <summary>Adds Graph-owned access paths and private schema without replacing populated host tables.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PopulatedUpgradePreservesHostRowsAndApplicationIndexes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);
        var upgraded = await ScaffoldUpgradeAsync(database, baseline, cancellationToken);

        // Act
        await database.MigrateAsync(upgraded, cancellationToken);

        // Assert
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(upgraded.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        await AssertCurrentSchemaAsync(database, upgraded, cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        Assert.Contains(catalog, row => row.Contains("HostNodePayloadLookup", StringComparison.Ordinal));
        Assert.Contains(catalog, row => row.Contains("HostEdgePayloadLookup", StringComparison.Ordinal));
    }

    /// <summary>Uses the public Graph API after migrating existing host data and rebuilding derived storage.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task MigratedHostDataSupportsPublicRebuildAndReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var upgraded = await PrepareUpgradeAsync(database, baseline, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);

        // Act
        var reachable = await RebuildAndReadAsync(database, upgraded, cancellationToken);

        // Assert
        Assert.Equal(1L, reachable);
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(upgraded.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    /// <summary>Reverses Graph schema ownership while preserving application data and history.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DownPreservesHostRowsAndRestoresBaselineCatalog(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var upgraded = await PrepareUpgradeAsync(database, baseline, cancellationToken);
        await RebuildAndReadAsync(database, upgraded, cancellationToken);
        var derived = await ReadDerivedCountsAsync(database, upgraded, cancellationToken);

        // Act
        await database.MigrateAsync(upgraded, cancellationToken, baseline.MigrationIds[0]);

        // Assert
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        Assert.Contains(derived, row => row.Count > 0);
    }

    /// <summary>Reapplies the same compiled migration after Down without changing host data.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReapplyAfterDownRestoresGraphSchemaAndPreservesHostRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var upgraded = await PrepareUpgradeAsync(database, baseline, cancellationToken);
        await RebuildAndReadAsync(database, upgraded, cancellationToken);
        var derived = await ReadDerivedCountsAsync(database, upgraded, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        await database.MigrateAsync(upgraded, cancellationToken, baseline.MigrationIds[0]);

        // Act
        await database.MigrateAsync(upgraded, cancellationToken);
        var reachable = await RebuildAndReadAsync(database, upgraded, cancellationToken);
        var reappliedDerived = await ReadDerivedCountsAsync(database, upgraded, cancellationToken);

        // Assert
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(upgraded.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        Assert.Contains(derived, row => row.Count > 0);
        Assert.Equal(derived, reappliedDerived);
        Assert.Equal(1L, reachable);
    }

    /// <summary>Rescaffolds against the actual compiled snapshot with no synthetic model substitution.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task UnchangedGraphRescaffoldHasEmptyUpAndDownAndNoPendingChanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var current = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "InitialGraph",
            null,
            cancellationToken);

        // Act
        var unchanged = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "UnchangedGraph",
            current,
            cancellationToken);

        // Assert
        using var context = database.CreateContext(unchanged.Stage, unchanged.Assembly);
        var migration = unchanged.GetMigration(context, 1);
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Removes a graph mapping through a forward migration while preserving host schema.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task MappingRetirementDropsOnlyGraphOwnedSchema(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);
        var parents = await PrepareParentKeysAsync(database, baseline, cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var current = await PrepareUpgradeAsync(database, parents, cancellationToken);
        await RebuildAndReadAsync(database, current, cancellationToken);
        var derived = await ReadDerivedCountsAsync(database, current, cancellationToken);
        var retired = await database.ScaffoldAsync(
            IsSqlite(database)
                ? GraphMigrationStage.RetiredToPreparedParents
                : GraphMigrationStage.Retired,
            "RetireGraph",
            current,
            cancellationToken);

        // Act
        await database.MigrateAsync(retired, cancellationToken);

        // Assert
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalog, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(retired.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        Assert.Contains(derived, row => row.Count > 0);
        using var context = database.CreateContext(retired.Stage, retired.Assembly);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Server index creation rejects conflicting names without advancing migration history.</summary>
    /// <param name="target">The actual native target selected for this migration lane.</param>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ConflictingHostIndexDoesNotReplaceDataOrAdvanceHistory(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await PrepareBaselineAsync(database, cancellationToken);
        var expected = await database.ReadDataAsync(cancellationToken);
        var upgraded = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "AddGraph",
            baseline,
            cancellationToken);

        await using var context = database.CreateContext(upgraded.Stage, upgraded.Assembly);
        var migration = upgraded.GetMigration(context, 1);
        var index = migration
            .UpOperations
            .OfType<CreateIndexOperation>()
            .First(operation =>
                operation.Table == "MigrationEdges" && operation.Columns.Contains(nameof(GraphMigrationEdge.Source)));

        var sql = context.GetService<ISqlGenerationHelper>();
        var create = $"""
            CREATE INDEX {sql.DelimitIdentifier(index.Name)}
            ON {sql.DelimitIdentifier(index.Table, index.Schema)} ({sql.DelimitIdentifier("Payload")})
            """;

        // WHY: Only identifiers from the actual generated migration and fixed host mapping enter this DDL.
        // No values, user input, or migration operation substitutes are interpolated.
        await context.Database.ExecuteSqlRawAsync(create, cancellationToken);
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        var conflicting = catalog
            .Where(row => row.StartsWith(
                $"index|{index.Table}|{index.Name}|",
                StringComparison.Ordinal))
            .ToArray();

        // Act
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(upgraded, cancellationToken));

        // Assert
        var failure = Assert.IsAssignableFrom<DbException>(error);
        Assert.Contains(index.Name, failure.Message, StringComparison.Ordinal);
        Assert.Equal(expected, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
        var after = await database.ReadCatalogAsync(cancellationToken);
        Assert.NotEmpty(conflicting);
        Assert.All(conflicting, row => Assert.Contains(row, after));
        DeleteExpectedFailureArtifacts(failure);
    }

    private static async Task<GraphMigrationChain> PrepareBaselineAsync(
        GraphMigrationDatabase database,
        CancellationToken cancellationToken
    )
    {
        var baseline = await database.ScaffoldAsync(GraphMigrationStage.Baseline, "Baseline", null, cancellationToken);
        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);

        return baseline;
    }

    private static async Task<long> RebuildAndReadAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        var isolation = GraphMigrationTargets.IsMySql(database.Target)
            ? IsolationLevel.RepeatableRead
            : IsolationLevel.Serializable;

        await using var transaction = await context.Database.BeginTransactionAsync(isolation, cancellationToken);
        var graph = context
            .Graph<GraphMigrationAccess>()
            .InGraph(1L);

        await graph.RebuildAsync(cancellationToken);
        var count = await graph
            .Structural()
            .ReachableFrom(10L)
            .Where(node => node.Key == 20L)
            .LongCountAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return count;
    }

    private static async Task<GraphMigrationChain> PrepareUpgradeAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain baseline,
        CancellationToken cancellationToken
    )
    {
        var upgraded = await ScaffoldUpgradeAsync(database, baseline, cancellationToken);

        await database.MigrateAsync(upgraded, cancellationToken);

        return upgraded;
    }

    private static async Task AssertCurrentSchemaAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        var catalog = await database.ReadCatalogAsync(cancellationToken);
        using var context = database.CreateContext(chain.Stage, chain.Assembly);
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        foreach (var table in model.Tables)
        {
            Assert.Contains(catalog,
                row => row == $"table|{table.Name}"
                    || row.StartsWith($"table|{table.Name}|", StringComparison.Ordinal));

            foreach (var index in table.Indexes)
            {
                var prefix = $"index|{table.Name}|{index.Name}|";
                var actual = catalog
                    .Where(row => row.StartsWith(prefix, StringComparison.Ordinal))
                    .ToArray();

                var expected = index.Columns.Select((column, ordinal) =>
                    FormattableString.Invariant($"{prefix}{(index.IsUnique ? 1 : 0)}|{ordinal + 1}|{column.Name}"));

                Assert.Equal(expected.Order(StringComparer.Ordinal), actual);
            }

            foreach (var foreignKey in table.ForeignKeyConstraints)
            {
                // WHY: SQLite exposes an engine-local FK ordinal instead of the declared constraint name.
                // Compare its full ordered relationship coordinates while retaining native names elsewhere.
                var principal = foreignKey.PrincipalTable.Name;
                var expected = foreignKey
                    .Columns
                    .Select((column, ordinal) => FormattableString.Invariant(
                        $"{ordinal + 1}|{column.Name}|{principal}|{foreignKey.PrincipalColumns[ordinal].Name}"))
                    .Order(StringComparer.Ordinal)
                    .ToArray();

                var prefix = $"foreign|{table.Name}|";
                var actual = catalog.Where(row => row.StartsWith(prefix, StringComparison.Ordinal));

                if (!database.Target.StartsWith("sqlite", StringComparison.Ordinal))
                {
                    actual = actual.Where(row => row.StartsWith(
                        prefix + foreignKey.Name + "|",
                        StringComparison.Ordinal));
                }

                var relationships = actual
                    .Select(row => row.Split('|'))
                    .GroupBy(fields => fields[2], StringComparer.Ordinal)
                    .Select(group => group
                        .Select(fields => string.Join('|', fields.Skip(3)))
                        .Order(StringComparer.Ordinal)
                        .ToArray())
                    .ToArray();

                Assert.Contains(relationships, coordinates => coordinates.SequenceEqual(expected));
            }
        }

        Assert.Contains(model.Tables, table => table.Name == "MigrationNodeProofs");
        Assert.Contains(model.Tables, table => table.Name.StartsWith("MigrationAdjacency", StringComparison.Ordinal));
        Assert.Contains(model.Tables, table => table.Name.StartsWith("MigrationWork", StringComparison.Ordinal));
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
