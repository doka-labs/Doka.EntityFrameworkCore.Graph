namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Executes actual public protected rebuilds and read-only inspections against installed native roles.
/// </summary>
public sealed class GraphAdjacencyRebuildTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyRebuildTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Uses every requested layout and both original identity forms on each selected server.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Selects malformed structure, missing nodes and physically retained filtered endpoints.</summary>
    public static TheoryData<string, string, bool, string> AuthoritativeProblems
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var problem in new[] { "kind", "absent-endpoint", "filtered-endpoint" })
                        {
                            cases.Add(target.Alias, layout, named, problem);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses both compact-node layouts and both logical original forms.</summary>
    public static TheoryData<string, string, bool> CompactNodeLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "nodes", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>
    /// A public rebuild initializes every participant, validates both directions and retains old generations.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExerciseAsync_Public_RebuildInitializesAndRepairsAllRequiredGenerationsWithoutHostEntities(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ExerciseAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                context,
                cancellationToken)
            : await ExerciseAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                context,
                cancellationToken);

        var readers = database.Probe.OpenReaders;
        var constructions = database.Probe.HostConstructions;
        var materializations = database.Probe.HostMaterializations;

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.FirstValid);
        Assert.True(result.SecondValid);
        Assert.Equal(GraphRebuildReadiness.Ready, result.Readiness);
        Assert.Equal([1UL, 2UL], result.Generations);
        Assert.Equal(2UL, result.Active);
        Assert.Null(result.Target);
        Assert.Equal([1, 1], result.Coverage);
        Assert.Equal(4L, result.OriginalRows);
        Assert.Equal(5L, result.NodeRows);
        Assert.Equal(0, readers);
        Assert.Equal(0, constructions);
        Assert.Equal(0, materializations);
    }

    /// <summary>Inspection and preview keep an uninitialized scope free of Graph DML.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PreviewAsync_InspectionAndPreview_DoNotCreateHeadersTargetsOrData(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var state = named
            ? await PreviewAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await PreviewAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();
        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        var generations = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation`",
            cancellationToken);

        // Assert
        Assert.False(state.Valid);
        Assert.Equal(GraphRebuildReadiness.Ready, state.Readiness);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Malformed authoritative kinds are diagnosed even before any derived generation exists.</summary>
    [Theory]
    [MemberData(nameof(AuthoritativeProblems))]
    public async Task InspectMalformedAsync_UninitializedValidationAndPreview_InspectAuthoritativeStructure(
        string target,
        string layout,
        bool named,
        string problem
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var corruption = problem switch
        {
            "kind" => "UPDATE `MaintOriginals` SET `Kind` = 'Z' WHERE `GraphId` = 7 AND `Kind` = 'D'",
            "absent-endpoint" => "DELETE FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'second'",
            "filtered-endpoint" => """
                UPDATE `MaintNodes` SET `Payload` = 'exclude' WHERE `GraphId` = 7 AND `Id` = 'second'
                """,
            _ => throw new InvalidOperationException("The authoritative fixture problem is unknown."),
        };

        await MaintenanceFixture.ExecuteAsync(context, corruption, cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await InspectMalformedAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await InspectMalformedAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.False(result.Valid);
        Assert.Equal(GraphRebuildReadiness.Blocked, result.Readiness);
        Assert.Contains(
            problem is "kind"
                ? GraphValidationCode.EdgeIdentity
                : GraphValidationCode.ReferenceIntegrity,
            result.Codes);

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Current scalar pages preserve real server-side payload filters without returning the payload.</summary>
    [Theory]
    [MemberData(nameof(CompactNodeLayouts))]
    public async Task
        RebuildAndValidateAsync_CurrentSourceProjection_KeepsFilterColumnsAvailableOnlyInsideTheNativeRoot(
            string target,
            string layout,
            bool named
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        var columns = new CurrentSourceColumns();
        await using var context = database.CreateContext(interceptor: columns);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE'), 7, 'filtered', 1, 'exclude')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var valid = named
            ? await RebuildAndValidateAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await RebuildAndValidateAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(MaintenanceFixture.NamedGraph)
                : typeof(MaintenanceFixture.SimpleGraph));

        var role = binding.Descriptor.Adjacency!.Tables.Single(role =>
            role.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The projected-source fixture lost its selected compact-node role.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var mappings = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE `S0` = 7 AND `Generation` = 1""",
            cancellationToken);

        var surviving = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7",
            cancellationToken);

        // Assert
        Assert.True(valid);
        Assert.Equal(4L, mappings);
        Assert.Equal(5L, surviving);
        Assert.NotEmpty(columns.Returned);
        Assert.All(columns.Returned, fields => Assert.DoesNotContain("Payload", fields));
        Assert.All(columns.Sql, sql => Assert.Contains("`Payload`", sql, StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static async Task<bool> RebuildAndValidateAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await graph.RebuildAsync(cancellationToken);
        var report = await graph.ValidateAsync(cancellationToken);

        return report.IsValid;
    }

    private static async Task<(bool Valid, GraphRebuildReadiness Readiness, GraphValidationCode[] Codes)>
        InspectMalformedAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var report = await graph.ValidateAsync(cancellationToken);
        var plan = await graph.PlanRebuildAsync(cancellationToken);

        return (report.IsValid, plan.Readiness, report
            .Findings
            .Select(finding => finding.Code)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
    }

    /// <summary>Captures actual schema SQL, FK mappings and native InnoDB details for every selected layout.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EnsureCreatedAsync_ActualAdjacencyDdl_PreservesCompleteNativeForeignKeyColumnCoherence(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = MaintenanceFixture.CreateUninitializedContext(database, layout, named);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var script = context.Database.GenerateCreateScript();
        _output.WriteLine(script);
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        foreach (var entity in model.GetEntityTypes())
        {
            var store = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                var principalStore = StoreObjectIdentifier.Create(
                    foreignKey.PrincipalEntityType,
                    StoreObjectType.Table);

                for (var index = 0; index < foreignKey.Properties.Count; index++)
                {
                    var from = foreignKey.Properties[index];
                    var to = foreignKey.PrincipalKey.Properties[index];
                    _output.WriteLine(
                        "FK "
                        + entity.GetTableName()
                        + "."
                        + from.Name
                        + " -> "
                        + foreignKey.PrincipalEntityType.GetTableName()
                        + "."
                        + to.Name
                        + ": "
                        + from.GetColumnType()
                        + "/"
                        + from.GetRelationalTypeMapping()
                            .StoreType
                        + "/"
                        + from.GetMaxLength()
                        + "/"
                        + (store is { } actual
                            ? from.GetCollation(actual)
                            : null)
                        + " => "
                        + to.GetColumnType()
                        + "/"
                        + to.GetRelationalTypeMapping()
                            .StoreType
                        + "/"
                        + to.GetMaxLength()
                        + "/"
                        + (principalStore is { } targetStore
                            ? to.GetCollation(targetStore)
                            : null));
                }
            }
        }

        await database.NativeLockObservationGate.WaitAsync(cancellationToken);
        Exception? failure;

        try
        {
            // Act
            failure = await Record.ExceptionAsync(() => context.Database.EnsureCreatedAsync(cancellationToken));

            if (failure is not null)
            {
                try
                {
                    await using var status = context
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    status.CommandText = "SHOW ENGINE INNODB STATUS";
                    await using var reader = await status.ExecuteReaderAsync(cancellationToken);

                    while (await reader.ReadAsync(cancellationToken))
                    {
                        _output.WriteLine("INNODB " + reader.GetString(2));
                    }
                }
                catch (Exception diagnosticFailure)
                {
                    _output.WriteLine("Native diagnostic failed: " + diagnosticFailure);
                }

                await using var columns = context
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                columns.CommandText = """
                SELECT TABLE_NAME, COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COALESCE(CHARACTER_SET_NAME, ''),
                COALESCE(COLLATION_NAME, '') FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()
                ORDER BY TABLE_NAME, ORDINAL_POSITION
                """;

                await using var actualColumns = await columns.ExecuteReaderAsync(cancellationToken);

                while (await actualColumns.ReadAsync(cancellationToken))
                {
                    _output.WriteLine(
                        "COLUMN "
                        + string.Join(
                            " | ",
                            Enumerable
                                .Range(0, 6)

                                // WHY: string.Join consumes this projection while the native column reader is still
                                // open.
                                // ReSharper disable once AccessToDisposedClosure
                                .Select(actualColumns.GetString)));
                }
            }
        }
        finally
        {
            database.NativeLockObservationGate.Release();
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<(bool Valid, GraphRebuildReadiness Readiness)> PreviewAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var report = await graph.ValidateAsync(cancellationToken);
        var preview = await graph.PlanRebuildAsync(cancellationToken);

        return (report.IsValid, preview.Readiness);
    }

    private static async Task<Roundtrip> ExerciseAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        NativeContext context,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var before = await graph.ValidateAsync(cancellationToken);
        var preview = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var first = await graph.ValidateAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var second = await graph.ValidateAsync(cancellationToken);
        var generations = new List<ulong>();
        var coverage = new List<int>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT `Generation`, `CoverageValidated` FROM `Maint_Generation` WHERE `S0` = 7
        ORDER BY `Generation`
        """;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                generations.Add(reader.GetFieldValue<ulong>(0));
                coverage.Add(reader.GetByte(1));
            }
        }

        command.CommandText = "SELECT `ActiveGeneration`, `TargetGeneration` FROM `Maint_Scope` WHERE `S0` = 7";
        ulong active;
        ulong? target;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The public rebuild did not produce its actual header.");
            }

            active = reader.GetFieldValue<ulong>(0);
            target = reader.IsDBNull(1)
                ? null
                : reader.GetFieldValue<ulong>(1);
        }

        var nodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes`",
            cancellationToken);

        var originals = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintOriginals`",
            cancellationToken);

        return new Roundtrip(
            before.IsValid,
            first.IsValid,
            second.IsValid,
            preview.Readiness,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            generations.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            coverage.ToArray(),
            active,
            target,
            nodes,
            originals);
    }

    /// <summary>Records real EF scalar result columns separately from the unchanged physical SQL root.</summary>
    private sealed class CurrentSourceColumns : DbCommandInterceptor
    {
        internal List<string[]> Returned { get; } = [];
        internal List<string> Sql { get; } = [];

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM `MaintNodes` AS p", StringComparison.Ordinal)
                && command.CommandText.Contains(") AS `wire`", StringComparison.Ordinal))
            {
                var columns = new string[result.FieldCount];

                for (var index = 0; index < columns.Length; index++)
                {
                    columns[index] = result.GetName(index);
                }

                Returned.Add(columns);
                Sql.Add(command.CommandText);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed record Roundtrip(
        bool BeforeValid,
        bool FirstValid,
        bool SecondValid,
        GraphRebuildReadiness Readiness,
        ulong[] Generations,
        int[] Coverage,
        ulong Active,
        ulong? Target,
        long NodeRows,
        long OriginalRows
    );
}

/// <summary>Shares one real schema/data setup for the two maintenance test responsibilities.</summary>
public static class MaintenanceFixture
{
    internal static TheoryData<string, string, bool> Layouts()
    {
        var result = new TheoryData<string, string, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var layout in new[] { "native", "nodes", "originals", "both" })
            {
                result.Add(target.Alias, layout, false);
                result.Add(target.Alias, layout, true);
            }
        }

        return result;
    }

    internal static async Task<NativeDatabase> CreateAsync(
        GraphDatabaseFixture servers,
        string target,
        string layout,
        bool named,
        CancellationToken cancellationToken,
        bool online = false
    )
    {
        var database = await servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout, named, online),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await ExecuteAsync(context, "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)", cancellationToken);
            await ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok'),
                (UNHEX('33333333333333333333333333333333'), 7, 'isolate', 1, 'ok'),
                (UNHEX('44444444444444444444444444444444'), 7, 'lonely', 1, 'ok'),
                (UNHEX('99999999999999999999999999999999'), 99, 'first', 1, 'ok')
                """,
                cancellationToken);

            await ExecuteAsync(
                context,
                """
                INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
                VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1),
                (UNHEX('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB'), 7, 'second', 'first', 'U', 1),
                (UNHEX('CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC'), 7, 'isolate', 'isolate', 'U', 1),
                (UNHEX('DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD'), 99, 'first', 'first', 'D', 1)
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    /// <summary>Uses the same owned transport and actual fixture mapping before schema creation.</summary>
    internal static NativeContext CreateUninitializedContext(
        NativeDatabase database,
        string layout,
        bool named
    )
    {
        var builder = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(builder, false, true);
        var context = new NativeContext(builder.Options)
        {
            Configuration = model => Configure(model, layout, named),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool online = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<Instance>()
            .ToTable("MaintGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Instance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("MaintNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        // WHY: The canonical identity is independent of the physical PK. Declare the Host
        // column requirement explicitly instead of relying on a graph role to change its schema.
        model
            .Entity<Node>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Node>()
            .Property(row => row.Payload)
            .HasColumnType("longtext");

        model
            .Entity<Node>()
            .HasQueryFilter(row => row.Payload != "exclude");

        model
            .Entity<Original>()
            .ToTable("MaintOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Original>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Original>()
            .Property(row => row.From)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Original>()
            .Property(row => row.To)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Original>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();

        if (named)
        {
            model.HasGraph<NamedGraph>(graph => Graph(graph, layout, online));
        }
        else
        {
            model.HasGraph<SimpleGraph>(graph => Graph(graph, layout, online));
        }
    }

    private static void Graph<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string layout,
        bool online
    )
        where TGraph : GraphAccess
    {
        graph
            .IsMixed()
            .AllowSelfEdges();

        if (typeof(TGraph) == typeof(NamedGraph))
        {
            graph.IsMultigraph();
        }

        graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<Node>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.Edges<Original>(source =>
        {
            source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind, "D", "U")
                .WhereSource(row => row.Enabled);

            if (typeof(TGraph) == typeof(NamedGraph))
            {
                source.HasEdgeKey(row => row.StorageId);
            }
        });

        graph.Adjacency(storage =>
        {
            storage.ToTables("Maint_");

            if (online)
            {
                storage.EnableOnlineRebuild();
            }

            if (layout is "nodes" or "both")
            {
                storage.CompactNodeReferences();
            }

            if (layout is "originals" or "both")
            {
                storage.CompactOriginalReferences();
            }
        });
    }

    internal static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Uses structural simple-edge identities over wide canonical node keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleGraph : GraphAccess<long, string>;

    /// <summary>Uses independent wide original identities and the same canonical node population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedGraph : GraphAccess<long, string, Guid>;

    /// <summary>Supplies the actual mapped instance lifetime row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Instance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies a wide physical principal and an independently scoped canonical node.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the wide physical principal identity.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native Unicode node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an unused client payload consumed only by the server filter.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Supplies authoritative mapped originals without Graph-managed Host tracking.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Original : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Original()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and independently named original key.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the original source key.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the original target key.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the custom native kind constant.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }
    }
}
