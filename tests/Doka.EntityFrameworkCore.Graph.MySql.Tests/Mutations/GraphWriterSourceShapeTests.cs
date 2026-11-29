namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies fixed writer source shapes without publishing a production writer capability.</summary>
public sealed class GraphWriterSourceShapeTests
{
    private static readonly string[] s_expectedStringGraphIdFromStorageId = ["GraphId", "FromStorageId"];
    private static readonly string[] s_expectedStringGraphIdToStorageId = ["GraphId", "ToStorageId"];
    private static readonly string[] s_expectedStringGraphIdStorageId = ["GraphId", "StorageId"];

    private static readonly string[] s_expectedStringTenantIdGraphIdStorageId =
        ["TenantId", "GraphId", "StorageId"];

    private static readonly string[] s_expectedStringTenantIdGraphId = ["TenantId", "GraphId"];

    private static readonly string[] s_expectedStringTenantIdGraphIdFromStorageIdTenantIdGraphIdToStorageId =
        ["TenantId,GraphId,FromStorageId", "TenantId,GraphId,ToStorageId"];

    private static readonly Guid s_primaryId = WriterReadBasisFixture.PrimaryNodeId;
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses owned native databases and records exact candidate and lock evidence.</summary>
    public GraphWriterSourceShapeTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Gets typed/named or base/derived roots as distinct native cases.</summary>
    public static TheoryData<string, bool> RootCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets both known non-TPH public-API restrictions.</summary>
    public static TheoryData<string, string> NonTphCases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, "TPT");
                cases.Add(target.Alias, "TPC");
            }

            return cases;
        }
    }

    /// <summary>Separates admitted and rejected split/owned dependency changes.</summary>
    public static TheoryData<string, bool, bool> DependencyCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Gets physical/view controls under default and disabled derived merging.</summary>
    public static TheoryData<string, string, bool> ViewCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var algorithm in new[] { "Physical", "MERGE", "TEMPTABLE", "UNDEFINED" })
                {
                    cases.Add(target.Alias, algorithm, false);
                    cases.Add(target.Alias, algorithm, true);
                }
            }

            return cases;
        }
    }

    /// <summary>RV10 resolves canonical Guid and physical long together under complete scope and EF filters.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task SingleOrDefaultAsync_Rv10ScopedPrincipal_ReturnsCurrentCanonicalAndPhysicalIdentityTogether(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var profile =
            await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Off, cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await WriteSentinelAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await OrdinaryPrincipal(host, named, 7, s_primaryId)
            .SingleAsync(cancellationToken);

        await using (var writer = fixture.CreateContext())
        {
            if (named)
            {
                await writer
                    .NamedNodes()
                    .Where(row => row.StorageId == 101)
                    .ExecuteUpdateAsync(
                        update => update
                            .SetProperty(row => row.Version, 2)
                            .SetProperty(row => row.Payload, "after"),
                        cancellationToken);
            }
            else
            {
                await writer
                    .Nodes
                    .Where(row => row.StorageId == 101)
                    .ExecuteUpdateAsync(
                        update => update
                            .SetProperty(row => row.Version, 2)
                            .SetProperty(row => row.Payload, "after"),
                        cancellationToken);
            }
        }

        await using var waiter = fixture.CreateContext();
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        WriterReadRow? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current =
            await CurrentPrincipal(host, named, 7, s_primaryId)
                .SingleOrDefaultAsync(cancellationToken));

        var sibling = await CurrentPrincipal(host, named, 8, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken);

        var absent = await CurrentPrincipal(host, named, 9, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken);

        var original = await host
            .Edges
            .AsNoTracking()
            .Where(row => row.StorageId == 201)
            .Select(row => new OriginalRead(row.GraphId, row.PublicId, row.FromStorageId, row.ToStorageId))
            .SingleAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = await ReadSentinelAsync(host, audit, cancellationToken);
        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter, named),
            "Payload",
            101,
            error is null,
            cancellationToken);

        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, profile, cancellationToken);
        Evidence(
            "RV10 "
            + (named
                ? "named"
                : "typed"),
            before,
            after,
            old,
            new
            {
                current,
                original,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(
            new WriterReadRow(
                101,
                7,
                s_primaryId,
                1,
                true,
                false,
                1,
                "before"),
            old);

        Assert.Equal(
            new WriterReadRow(
                101,
                7,
                s_primaryId,
                1,
                true,
                false,
                2,
                "after"),
            current);

        Assert.Equal(
            new WriterReadRow(
                801,
                8,
                s_primaryId,
                1,
                true,
                false,
                1,
                "other-scope"),
            sibling);

        Assert.Null(absent);
        Assert.Equal(new OriginalRead(7, new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 101, 102), original);
        Assert.Equal("shape-host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        AssertSession(before, after);
        AssertProtection(
            protection,
            named
                ? "WriterNamedNodes"
                : "WriterNodes");

        AssertPrincipalForeignKeys(host);
        AssertMappedParameters(fixture.Probe.Commands, host, named);
        AssertClean(fixture, host, audit);
    }

    private static IQueryable<WriterReadRow> CurrentPrincipal(
        WriterReadBasisContext context,
        bool named,
        long graph,
        Guid id
    ) => named
        ? WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .CurrentNamedRoot(
                    context,
                    graph,
                    id,
                    WriterReadLock.Share)
                .Where(row => row.Enabled))
        : WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .CurrentRoot(
                    context,
                    graph,
                    id,
                    WriterReadLock.Share)
                .Where(row => row.Enabled));

    private static IQueryable<WriterReadRow> OrdinaryPrincipal(
        WriterReadBasisContext context,
        bool named,
        long graph,
        Guid id
    ) => named
        ? WriterReadBasisFixture.ProjectNodes(
            context
                .NamedNodes()
                .AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(row => row.GraphId == graph && row.PublicId == id && row.Enabled))
        : WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .OrdinaryRoot(context, graph, id)
                .Where(row => row.Enabled));

    private static IQueryable<ShapeRead> ConvertedRoot(
        ShapeContext context,
        long tenant,
        long graph
    ) => Locked(
            context.Set<ConvertedNode>(),
            context,
            context.Model.FindEntityType(typeof(ConvertedNode))!,
            graph,
            s_primaryId,
            tenant)
        .Where(row => row.Enabled)
        .Select(row => new ShapeRead(row.StorageId, row.GraphId, row.PublicId, row.Enabled, row.Version, row.Payload));

    private static IQueryable<ShapeRead> TphRoot(
        ShapeContext context,
        bool derived,
        Guid id
    )
    {
        var root = derived
            ? Locked(context.Set<MemberNode>(), context, context.Model.FindEntityType(typeof(MemberNode))!, 7, id)
            : Locked(
                    context.Set<HierarchyNode>(),
                    context,
                    context.Model.FindEntityType(typeof(HierarchyNode))!,
                    7,
                    id)
                .OfType<MemberNode>();

        return root
            .Where(row => row.Enabled)
            .Select(row => new ShapeRead(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.Enabled,
                row.Version,
                row.MemberNote));
    }

    private static IQueryable<ShapeRead> SharedProjection(
        IQueryable<SharedOwner> root
    ) => root.Select(row => new ShapeRead(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.Detail.Enabled,
        row.Detail.Version,
        row.Detail.Payload));

    private static IQueryable<ShapeRead> ViewProjection(
        IQueryable<ViewRow> root
    ) => root.Select(row => new ShapeRead(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.Enabled,
        row.Version,
        row.Payload));

    private static IQueryable<TEntity> Locked<TEntity>(
        DbSet<TEntity> set,
        DbContext context,
        IEntityType entity,
        long graph,
        Guid id,
        long? tenant = null
    )
        where TEntity : class
    {
        var sql = LockingSourceSql(context, entity, tenant.HasValue);
        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var parameters = new List<object>
        {
            entity.FindProperty("GraphId")!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "graph", graph, false),
            entity.FindProperty("PublicId")!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "node", id, false),
        };

        if (tenant is { } scopeTenant)
        {
            parameters.Add(
                entity.FindProperty("TenantId")!
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, "tenant", scopeTenant, false));
        }

        return set

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .FromSqlRaw(sql, parameters.ToArray())
            .AsNoTracking()
            .IgnoreAutoIncludes();
    }

    /// <summary>Builds complete locking SQL from quoted mapped identifiers and scope shape only.</summary>
    /// <remarks>Graph, node and tenant values enter only the separate mapped DbParameters.</remarks>
    private static string LockingSourceSql(
        DbContext context,
        IEntityType entity,
        bool includeTenant
    )
    {
        var store = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();
        var root = entity.GetRootType();
        var columns = new[] { root }
            .Concat(root.GetDerivedTypes())
            .SelectMany(type => type.GetDeclaredProperties())
            .Select(property => property.GetColumnName(store))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Select(name => $$"""n.{{helper.DelimitIdentifier(name)}}""");

        var sql = $$"""
            SELECT {{string.Join(", ", columns)}}
            FROM {{helper.DelimitIdentifier(store.Name, store.Schema)}} AS n
            WHERE n.{{helper.DelimitIdentifier(entity.FindProperty("GraphId")!.GetColumnName(store)!)}} = @graph
            AND n.{{helper.DelimitIdentifier(entity.FindProperty("PublicId")!.GetColumnName(store)!)}} = @node
            """;

        if (includeTenant)
        {
            sql += $$"""
                 AND n.{{helper.DelimitIdentifier(entity.FindProperty("TenantId")!.GetColumnName(store)!)}} =
                @tenant
                """;
        }

        return $$"""{{sql}} LOCK IN SHARE MODE""";
    }

    private static StoreObjectIdentifier Store(
        IEntityType entity
    ) => entity.GetViewName() is { } view
        ? StoreObjectIdentifier.View(view, entity.GetViewSchema())
        : StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());

    private static ShapeContext CreateShape(
        WriterReadBasisFixture fixture,
        ShapeProfile profile
    )
    {
        var options = new DbContextOptionsBuilder<ShapeContext>();
        fixture.Database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Singleton<IModelCacheKeyFactory, ShapeModelCacheKeyFactory>()));

        return new ShapeContext(options.Options, profile);
    }

    private static async Task InitializeShapeAsync(
        WriterReadBasisFixture fixture,
        ShapeProfile profile,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateShape(fixture, profile);

        // WHY: The shared fixture's base tables already exist; EnsureCreated would omit these distinct tables.
        await context
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        if (profile is ShapeProfile.Converted)
        {
            context.AddRange(
                new ConvertedNode
                {
                    StorageId = 101,
                    TenantId = 1,
                    GraphId = 7,
                    PublicId = s_primaryId,
                    Enabled = true,
                    Version = 1,
                    Payload = "before",
                },
                new ConvertedNode
                {
                    StorageId = 801,
                    TenantId = 1,
                    GraphId = 8,
                    PublicId = s_primaryId,
                    Enabled = true,
                    Version = 1,
                    Payload = "other-scope",
                },
                new ConvertedNode
                {
                    StorageId = 201,
                    TenantId = 2,
                    GraphId = 7,
                    PublicId = s_primaryId,
                    Enabled = true,
                    Version = 1,
                    Payload = "other-tenant",
                },
                new ConvertedEdge
                {
                    StorageId = 301,
                    TenantId = 1,
                    GraphId = 7,
                    FromStorageId = 101,
                    ToStorageId = 101,
                });
        }
        else if (profile is ShapeProfile.Tph)
        {
            context.AddRange(
                new MemberNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    PublicId = s_primaryId,
                    TenantId = 1,
                    Enabled = true,
                    Version = 1,
                    Payload = "owner-before",
                    MemberNote = "member-before",
                },
                new OtherNode
                {
                    StorageId = 102,
                    GraphId = 7,
                    PublicId = WriterReadBasisFixture.SecondaryNodeId,
                    TenantId = 1,
                    Enabled = true,
                    Version = 1,
                    Payload = "other",
                    OtherNote = "not-member",
                },
                new MemberNode
                {
                    StorageId = 103,
                    GraphId = 7,
                    PublicId = WriterReadBasisFixture.DisabledNodeId,
                    TenantId = 1,
                    Enabled = false,
                    Version = 1,
                    Payload = "disabled",
                    MemberNote = "disabled",
                },
                new MemberNode
                {
                    StorageId = 104,
                    GraphId = 7,
                    PublicId = WriterReadBasisFixture.DeletedNodeId,
                    TenantId = 1,
                    Enabled = true,
                    Deleted = true,
                    Version = 1,
                    Payload = "deleted",
                    MemberNote = "deleted",
                },
                new MemberNode
                {
                    StorageId = 105,
                    GraphId = 7,
                    PublicId = WriterReadBasisFixture.OtherTenantNodeId,
                    TenantId = 2,
                    Enabled = true,
                    Version = 1,
                    Payload = "tenant-two",
                    MemberNote = "tenant-two",
                });
        }
        else
        {
            context.Add(
                new SharedOwner
                {
                    StorageId = 101,
                    GraphId = 7,
                    PublicId = s_primaryId,
                    TenantId = 1,
                    Version = 1,
                    Payload = "owner-before",
                    Detail = new SharedDetail
                    {
                        StorageId = 101,
                        Enabled = true,
                        Version = 1,
                        Payload = "detail-before",
                    },
                });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task<ProtectionResult> FinishWithProtectionAsync(
        DbContext host,
        DbContext waiter,
        WriterReadBasisContext audit,
        IDbContextTransaction transaction,
        IEntityType entity,
        string payload,
        long storage,
        bool attempt,
        CancellationToken cancellationToken
    )
    {
        WriterLockWaitObservation? wait = null;
        Exception? waitError = null;
        Exception? completionError = null;
        int? affected = null;
        Task<int>? task = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        try
        {
            if (attempt)
            {
                await waiter.Database.OpenConnectionAsync(cancellationToken);
                var waiting = ((MySqlConnection)waiter.Database.GetDbConnection()).ServerThread;
                var blocking = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
                var store = Store(entity);
                var helper = waiter.GetService<ISqlGenerationHelper>();
                await using var parameterCommand = waiter
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                var parameters = new object[]
                {
                    entity.FindProperty(payload)!
                        .GetRelationalTypeMapping()
                        .CreateParameter(parameterCommand, "payload", "competitor-after-host", false),
                    entity.FindProperty("StorageId")!
                        .GetRelationalTypeMapping()
                        .CreateParameter(parameterCommand, "storage", storage, false),
                };

                var sql = $$"""
                    UPDATE {{helper.DelimitIdentifier(store.Name, store.Schema)}} SET
                    {{helper.DelimitIdentifier(entity.FindProperty(payload)!.GetColumnName(store)!)}} = @payload
                    WHERE {{helper.DelimitIdentifier(entity.FindProperty("StorageId")!.GetColumnName(store)!)}}
                    = @storage
                    """;

                task = waiter.Database.ExecuteSqlRawAsync(sql, parameters, watchdog.Token);
                wait = await WriterReadBasisFixture.WaitForLockAsync(audit, task, waiting, blocking, watchdog.Token);
            }
        }
        catch (Exception failure)
        {
            waitError = failure;
        }

        // WHY: Always release the holder before draining the original waiter and disposing its context.
        var rollbackError = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));
        var disposeError = await Record.ExceptionAsync(async () => await transaction.DisposeAsync());

        if (task is not null)
        {
            completionError = await Record.ExceptionAsync(async () => affected = await task);
        }

        return new ProtectionResult(wait, waitError, completionError, rollbackError, disposeError, affected);
    }

    private static async Task<WriterOwnedSessionProfile> OpenShapeSessionAsync(
        ShapeContext context,
        WriterReadBasisContext audit,
        bool? derivedMerge,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        var original = await ReadFactsAsync(context, audit, cancellationToken);
        if (original.IsMariaDb)
        {
            await ExecuteNativeAsync(context, audit, "SET SESSION innodb_snapshot_isolation=0", cancellationToken);
        }

        if (derivedMerge is { } merge)
        {
            await ExecuteNativeAsync(
                context,
                audit,
                $$"""
                SET SESSION optimizer_switch='derived_merge={{(merge
                    ? "on'"
                    : "off'")}}
                """,
                cancellationToken);
        }

        return new WriterOwnedSessionProfile(original, await ReadFactsAsync(context, audit, cancellationToken));
    }

    private static async Task RestoreShapeSessionAsync(
        ShapeContext context,
        WriterReadBasisContext audit,
        WriterOwnedSessionProfile profile,
        CancellationToken cancellationToken
    )
    {
        var current = await ReadFactsAsync(context, audit, cancellationToken);

        if (current.InTransaction
            || context.Database.CurrentTransaction is not null
            || current.ConnectionId != profile.Applied.ConnectionId
            || !ReferenceEquals(current.Connection, profile.Applied.Connection))
        {
            throw new InvalidOperationException("Cannot restore an owned session across a live or replaced Host.");
        }

        if (profile.Original.IsMariaDb)
        {
            await ExecuteNativeAsync(
                context,
                audit,
                $$"""
                SET SESSION innodb_snapshot_isolation={{(profile.Original.SnapshotIsolation
                    ? "1"
                    : "0")}}
                """,
                cancellationToken);
        }

        await using var command = Command(context, "SET SESSION optimizer_switch=@optimizer");
        var parameter = command.CreateParameter();
        parameter.ParameterName = "optimizer";
        parameter.DbType = DbType.String;
        parameter.Value = profile.Original.OptimizerSwitch;
        command.Parameters.Add(parameter);
        audit.RecordNative(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
        var restored = await ReadFactsAsync(context, audit, cancellationToken);
        Assert.Equal(profile.Original.SnapshotIsolation, restored.SnapshotIsolation);
        Assert.Equal(profile.Original.OptimizerSwitch, restored.OptimizerSwitch);
    }

    private static Task<WriterSessionFacts> ReadFactsAsync(
        DbContext context,
        WriterReadBasisContext audit,
        CancellationToken cancellationToken
    ) => WriterReadBasisFixture.ReadSessionAsync(context, audit, cancellationToken);

    private static async Task ExecuteNativeAsync(
        DbContext context,
        WriterReadBasisContext audit,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, sql);
        audit.RecordNative(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand Command(
        DbContext context,
        string sql
    )
    {
        var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        return command;
    }

    private static Task<int> WriteSentinelAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlInterpolatedAsync(

        // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
        // ReSharper disable once StringLiteralAsInterpolationArgument
        $"UPDATE `WriterSentinels` SET `Value`={"shape-host-pending"} WHERE `Id`={1L}",
        cancellationToken);

    private static async Task<string?> ReadSentinelAsync(
        DbContext context,
        WriterReadBasisContext audit,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, "SELECT `Value` FROM `WriterSentinels` WHERE `Id`=1");
        audit.RecordNative(command, "scalar");

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task<string> ReadColumnAsync(
        DbContext context,
        WriterReadBasisContext audit,
        string table,
        string column,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            """
            SELECT CONCAT(COLUMN_TYPE,'|',CHARACTER_SET_NAME,'|',COLLATION_NAME,'|',IS_NULLABLE)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=@table AND COLUMN_NAME=@column
            """);

        foreach (var pair in new[] { ("table", table), ("column", column) })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = pair.Item1;
            parameter.DbType = DbType.String;
            parameter.Size = 64;
            parameter.Value = pair.Item2;
            command.Parameters.Add(parameter);
        }

        audit.RecordNative(command, "scalar");

        return (string)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("The selected native source column is absent."));
    }

    private static async Task<string> ReadDetailOracleAsync(
        WriterReadBasisFixture fixture,
        ShapeProfile profile,
        IEntityType entity,
        WriterReadBasisContext audit,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateShape(fixture, profile);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var store = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();

        string Column(
            string name
        ) => helper.DelimitIdentifier(entity.FindProperty(name)!.GetColumnName(store)!);

        await using var command = Command(
            context,
            $$"""
            SELECT {{Column("Enabled")}},{{Column("Version")}},{{Column("Payload")}}
            FROM {{helper.DelimitIdentifier(store.Name, store.Schema)}}
            WHERE {{Column("StorageId")}}=101
            """);

        audit.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        audit.NativeReaderOpened();

        try
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The independent current dependency oracle is absent.");
            }

            return reader.GetBoolean(0)
                + "|"
                + reader
                    .GetInt64(1)
                    .ToString(CultureInfo.InvariantCulture)
                + "|"
                + reader.GetString(2);
        }
        finally
        {
            audit.NativeReaderClosed();
        }
    }

    private static string ViewEntityName(
        string algorithm
    ) => "WriterShape.View." + algorithm;

    private static async Task CreateViewsAsync(
        ShapeContext context,
        CancellationToken cancellationToken
    )
    {
        var entity = context.Model.FindEntityType(ViewEntityName("Physical"))!;
        var table = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();
        var columns = string.Join(
            ",",
            entity
                .GetProperties()
                .Select(property => helper.DelimitIdentifier(property.GetColumnName(table)!)));

        foreach (var algorithm in new[] { "MERGE", "TEMPTABLE", "UNDEFINED" })
        {
            var view = context.Model.FindEntityType(ViewEntityName(algorithm))!;
            var sql = $$"""
                CREATE ALGORITHM={{algorithm}} VIEW
                {{helper.DelimitIdentifier(view.GetViewName()!, view.GetViewSchema())}} AS
                SELECT {{columns}}
                FROM {{helper.DelimitIdentifier(table.Name, table.Schema)}}
                """;

            await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        }
    }

    private static async Task<string> ReadViewAlgorithmAsync(
        ShapeContext context,
        WriterReadBasisContext audit,
        string view,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            $$"""
            SHOW CREATE VIEW {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(view)}}
            """);

        audit.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        audit.NativeReaderOpened();

        try
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The actual stored view definition is absent.");
            }

            var match = Regex.Match(
                reader.GetString(1),
                @"\bALGORITHM=(MERGE|TEMPTABLE|UNDEFINED)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            return match.Success
                ? match
                    .Groups[1]
                    .Value
                    .ToUpperInvariant()
                : throw new InvalidOperationException("The stored view has no recognized explicit algorithm.");
        }
        finally
        {
            audit.NativeReaderClosed();
        }
    }

    private static string OptimizerValue(
        string settings,
        string name
    ) => settings
        .Split(',')
        .Single(setting => setting.StartsWith($$"""{{name}}=""", StringComparison.Ordinal))
        [(name.Length + 1)..];

    private static void AssertSession(
        WriterSessionFacts before,
        WriterSessionFacts after
    )
    {
        Assert.False(before.SnapshotIsolation);
        Assert.True(after.InTransaction);
        Assert.Equal("REPEATABLE-READ", after.SessionIsolation);
        Assert.Equal(before.SnapshotIsolation, after.SnapshotIsolation);
        Assert.Equal(before.Autocommit, after.Autocommit);
        Assert.Equal(before.OptimizerSwitch, after.OptimizerSwitch);
        Assert.Equal(before.ConnectionId, after.ConnectionId);
        Assert.Same(before.Connection, after.Connection);
        Assert.Equal(before.ContextRental, after.ContextRental);
        Assert.Equal(before.TransactionId, after.TransactionId);
        Assert.Same(before.NativeTransaction, after.NativeTransaction);
        Assert.Equal(0, after.TrackedEntries);
    }

    private static void AssertProtection(
        ProtectionResult result,
        string table
    )
    {
        Assert.Null(result.WaitError);
        Assert.Null(result.CompletionError);
        Assert.Null(result.RollbackError);
        Assert.Null(result.DisposeError);
        Assert.Equal(1, result.Affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(result.Wait);

        Assert.Equal("LOCK WAIT", wait.WaitingState);
        Assert.Equal("RECORD", wait.Requested.Type);
        Assert.Equal(
            table,
            wait
                .Requested
                .Table[(wait.Requested.Table.LastIndexOf('.') + 1)..]
                .Trim('`', '"'));

        Assert.Equal(
            table,
            wait
                .Blocking
                .Table[(wait.Blocking.Table.LastIndexOf('.') + 1)..]
                .Trim('`', '"'));
    }

    private static void AssertUnprotectedCandidate(
        ProtectionResult result
    )
    {
        // WHY: This exact diagnostic is raised only after the original UPDATE finished before holder release.
        var failure = Assert.IsType<InvalidOperationException>(result.WaitError);

        Assert.Equal("The competing task completed successfully before a native wait proof.", failure.Message);
        Assert.Null(result.Wait);
        Assert.Null(result.CompletionError);
        Assert.Null(result.RollbackError);
        Assert.Null(result.DisposeError);
        Assert.Equal(1, result.Affected);
    }

    private static void AssertPrincipalForeignKeys(
        WriterReadBasisContext context
    )
    {
        var edge = context.Model.FindEntityType(typeof(WriterReadEdge))!;
        var source = edge.FindNavigation(nameof(WriterReadEdge.Source))!.ForeignKey;
        var target = edge.FindNavigation(nameof(WriterReadEdge.Target))!.ForeignKey;

        Assert.Equal(s_expectedStringGraphIdFromStorageId, source.Properties.Select(property => property.Name));
        Assert.Equal(s_expectedStringGraphIdToStorageId, target.Properties.Select(property => property.Name));
        Assert.All(
            new[] { source, target },
            foreignKey => Assert.Equal(
                s_expectedStringGraphIdStorageId,
                foreignKey.PrincipalKey.Properties.Select(property => property.Name)));
    }

    private static void AssertMappedParameters(
        IReadOnlyList<NativeCommandObservation> commands,
        WriterReadBasisContext context,
        bool named
    )
    {
        var expected = WriterReadBasisFixture.NodeParameters(context, 7, s_primaryId, named);
        var command = Assert.Single(
            commands,
            candidate => candidate.Sql.Contains(
                    "LOCK IN SHARE MODE",
                    StringComparison.Ordinal)
                && candidate.Parameters.Any(parameter =>
                    parameter.Name.TrimStart('@') == "graph" && Equals(parameter.Value, 7L)));

        foreach (var parameter in expected)
        {
            var actual = Assert.Single(command.Parameters, item => item.Name.TrimStart('@') == parameter.ParameterName);
            Assert.Equal(parameter.DbType, actual.DbType);
            Assert.Equal(parameter.Size, actual.Size);
            Assert.Equal(parameter.Precision, actual.Precision);
            Assert.Equal(parameter.Scale, actual.Scale);
            Assert.Equal(parameter.Value, actual.Value);
        }
    }

    private static void AssertClean(
        WriterReadBasisFixture fixture,
        DbContext context,
        WriterReadBasisContext audit
    )
    {
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.HostConstructions);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.All(fixture.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.DoesNotContain(
            fixture.Probe.Commands,
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    private void Evidence(
        string scenario,
        WriterSessionFacts before,
        WriterSessionFacts after,
        object? old,
        object? current,
        Exception? error,
        ProtectionResult protection,
        WriterReadBasisFixture fixture,
        WriterReadBasisContext audit
    )
    {
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    scenario,
                    before.Version,
                    before.SessionIsolation,
                    before.SnapshotIsolation,
                    before.Autocommit,
                    before.OptimizerSwitch,
                    before.ConnectionId,
                    before.ContextRental,
                    before.TransactionId,
                    after.InTransaction,
                    after.TrackedEntries,
                    SameConnection = ReferenceEquals(before.Connection, after.Connection),
                    SameTransaction = ReferenceEquals(before.NativeTransaction, after.NativeTransaction),
                    Old = old,
                    Current = current,
                    Error = ErrorFacts(error),
                    protection.Wait,
                    WaitError = ErrorFacts(protection.WaitError),
                    CompletionError = ErrorFacts(protection.CompletionError),
                    RollbackError = ErrorFacts(protection.RollbackError),
                    protection.Affected,
                    DisposeError = ErrorFacts(protection.DisposeError),
                }));

        foreach (var command in fixture.Probe.Commands.Concat(audit.NativeCommands))
        {
            _output.WriteLine(command.Sql);
            _output.WriteLine(JsonSerializer.Serialize(command.Parameters));
        }
    }

    private static object? ErrorFacts(
        Exception? error
    ) => error is null
        ? null
        : new
        {
            Type = error.GetType()
                .FullName,
            error.Message,
            (error as MySqlException)?.Number,
            (error as MySqlException)?.SqlState,
        };

    /// <summary>RV10 never turns excluded or missing principals into a usable physical FK.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task Add_Rv10HiddenMissingAndNonparticipatingPrincipals_YieldNoPhysicalKey(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var profile =
            await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Off, cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        await using var waiter = fixture.CreateContext(tenant: 2);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var excluded = new List<WriterReadRow?>();
        using var observation = fixture.Probe.Observe();

        // Act
        foreach (var id in new[]
            {
                WriterReadBasisFixture.DisabledNodeId,
                WriterReadBasisFixture.DeletedNodeId,
                WriterReadBasisFixture.OtherTenantNodeId,
                Guid.Empty,
            })
        {
            excluded.Add(
                await CurrentPrincipal(host, named, 7, id)
                    .SingleOrDefaultAsync(cancellationToken));
        }

        // WHY: Tenant values change only between complete executions, not inside one query.
        host.TenantId = 2;
        var ownTenant = await CurrentPrincipal(host, named, 7, WriterReadBasisFixture.OtherTenantNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter, named),
            "Payload",
            105,
            true,
            cancellationToken);

        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, profile, cancellationToken);
        Evidence(
            "RV10 excluded "
            + (named
                ? "named"
                : "typed"),
            before,
            after,
            excluded,
            ownTenant,
            null,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Collection(excluded, Assert.Null, Assert.Null, Assert.Null, Assert.Null);
        Assert.Equal(
            new WriterReadRow(
                105,
                7,
                WriterReadBasisFixture.OtherTenantNodeId,
                2,
                true,
                false,
                1,
                "tenant-two-before"),
            ownTenant);

        AssertSession(before, after);
        AssertProtection(
            protection,
            named
                ? "WriterNamedNodes"
                : "WriterNodes");

        AssertPrincipalForeignKeys(host);
        AssertClean(fixture, host, audit);
    }

    /// <summary>RV10 preserves every composite scope component and the host's converted Guid facets.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SingleOrDefaultAsync_Rv10ConvertedGuidAndCompositeScope_KeepNativeIdentityAndFacets(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, ShapeProfile.Converted, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Converted);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        var facets = await ReadColumnAsync(host, audit, "WriterConvertedNodes", "PublicId", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await host
            .Set<ConvertedNode>()
            .AsNoTracking()
            .Where(row => row.StorageId == 101)
            .Select(row => new ShapeRead(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.Enabled,
                row.Version,
                row.Payload))
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, ShapeProfile.Converted))
        {
            await writer
                .Set<ConvertedNode>()
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.Payload, "after"),
                    cancellationToken);
        }

        await using var waiter = CreateShape(fixture, ShapeProfile.Converted);
        var entity = host.Model.FindEntityType(typeof(ConvertedNode))!;
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await ConvertedRoot(host, 1, 7)
            .SingleOrDefaultAsync(cancellationToken));

        var sibling = await ConvertedRoot(host, 1, 8)
            .SingleOrDefaultAsync(cancellationToken);

        var wrongTenant = await ConvertedRoot(host, 2, 7)
            .SingleOrDefaultAsync(cancellationToken);

        host.TenantId = 2;
        var ownTenant = await ConvertedRoot(host, 2, 7)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            entity,
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "RV10 converted composite " + facets,
            before,
            after,
            old,
            new
            {
                current,
                sibling,
                wrongTenant,
                ownTenant,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "before"), old);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 2, "after"), current);
        Assert.Equal(new ShapeRead(801, 8, s_primaryId, true, 1, "other-scope"), sibling);
        Assert.Null(wrongTenant);
        Assert.Equal(new ShapeRead(201, 7, s_primaryId, true, 1, "other-tenant"), ownTenant);
        Assert.Equal("char(36)|ascii|ascii_bin|NO", facets);
        var guid = entity.FindProperty("PublicId")!;
        Assert.Equal(typeof(Guid), guid.ClrType);
        Assert.Equal(
            typeof(string),
            guid.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Equal(36, guid.GetMaxLength());
        await using var parameterCommand = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        var expectedParameter = guid
            .GetRelationalTypeMapping()
            .CreateParameter(parameterCommand, "node", s_primaryId, false);

        var nodeParameters = fixture
            .Probe
            .Commands
            .SelectMany(command => command.Parameters)
            .Where(parameter => parameter.Name.TrimStart('@') == "node")
            .ToArray();

        Assert.NotEmpty(nodeParameters);

        // WHY: Native column width and parameter Size are distinct; this host mapping uses Size=0.
        Assert.All(
            nodeParameters,
            parameter =>
            {
                Assert.Equal(DbType.StringFixedLength, parameter.DbType);
                Assert.Equal("String", parameter.NativeType);
                Assert.Equal(expectedParameter.Size, parameter.Size);
                Assert.Equal(expectedParameter.Precision, parameter.Precision);
                Assert.Equal(expectedParameter.Scale, parameter.Scale);
                Assert.Equal("11111111-1111-1111-1111-111111111111", parameter.Value);
            });

        var edge = host.Model.FindEntityType(typeof(ConvertedEdge))!;
        Assert.All(
            edge.GetForeignKeys(),
            foreignKey =>
            {
                Assert.Equal(
                    s_expectedStringTenantIdGraphIdStorageId,
                    foreignKey.PrincipalKey.Properties.Select(property => property.Name));

                Assert.Equal(
                    s_expectedStringTenantIdGraphId,
                    foreignKey
                        .Properties
                        .Take(2)
                        .Select(property => property.Name));
            });

        Assert.Equal(
            s_expectedStringTenantIdGraphIdFromStorageIdTenantIdGraphIdToStorageId,
            edge
                .GetForeignKeys()
                .Select(foreignKey => string.Join(",", foreignKey.Properties.Select(property => property.Name)))
                .Order(StringComparer.Ordinal));

        AssertSession(before, after);
        AssertProtection(protection, "WriterConvertedNodes");
        AssertClean(fixture, host, audit);
    }

    /// <summary>RV11 executes actual TPH base/derived roots with discriminator and normal filters.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task SingleOrDefaultAsync_Rv11TphRoots_KeepCurrentDerivedPayloadDiscriminatorAndFilters(
        string target,
        bool derivedRoot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, ShapeProfile.Tph, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Tph);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await host
            .Set<MemberNode>()
            .AsNoTracking()
            .Where(row => row.StorageId == 101)
            .Select(row => new ShapeRead(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.Enabled,
                row.Version,
                row.MemberNote))
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, ShapeProfile.Tph))
        {
            await writer
                .Set<MemberNode>()
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.MemberNote, "member-after"),
                    cancellationToken);
        }

        await using var waiter = CreateShape(fixture, ShapeProfile.Tph);
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await TphRoot(host, derivedRoot, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken));

        var wrongSubtype = await TphRoot(host, derivedRoot, WriterReadBasisFixture.SecondaryNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var disabled = await TphRoot(host, derivedRoot, WriterReadBasisFixture.DisabledNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var deleted = await TphRoot(host, derivedRoot, WriterReadBasisFixture.DeletedNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var wrongTenant = await TphRoot(host, derivedRoot, WriterReadBasisFixture.OtherTenantNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            host.Model.FindEntityType(typeof(MemberNode))!,
            "MemberNote",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "RV11 TPH "
            + (derivedRoot
                ? "derived"
                : "base-OfType"),
            before,
            after,
            old,
            current,
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "member-before"), old);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 2, "member-after"), current);
        Assert.Null(wrongSubtype);
        Assert.Null(disabled);
        Assert.Null(deleted);
        Assert.Null(wrongTenant);
        Assert.NotNull(host.Model.FindEntityType(typeof(MemberNode))!.FindDiscriminatorProperty());
        Assert.Contains(
            fixture.Probe.Commands,
            command => command.Sql.Contains("`Kind`", StringComparison.Ordinal)
                && command.Sql.Contains("member", StringComparison.Ordinal));

        AssertSession(before, after);
        AssertProtection(protection, "WriterHierarchyRows");
        AssertClean(fixture, host, audit);
    }

    /// <summary>RV11 pins unqualified current-read candidates whose normal dependency aliases remain stale.</summary>
    [Theory]
    [MemberData(nameof(DependencyCases))]
    public async Task Locked_Rv11_SplitAndOwnedCurrentReadCandidatesAreUnqualifiedWithStaleDependencyAliases(
        string target,
        bool owned,
        bool enabledAfter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var shape = owned
            ? ShapeProfile.Owned
            : ShapeProfile.Split;

        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, shape, cancellationToken);
        await using var host = CreateShape(fixture, shape);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await SharedProjection(
                host
                    .Set<SharedOwner>()
                    .AsNoTracking())
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, shape))
        {
            var row = await writer
                .Set<SharedOwner>()
                .Include(value => value.Detail)
                .SingleAsync(cancellationToken);

            row.Detail.Enabled = enabledAfter;
            row.Detail.Version = 2;
            row.Detail.Payload = "detail-after";
            await writer.SaveChangesAsync(cancellationToken);
        }

        var detail = host.Model.FindEntityType(typeof(SharedOwner))!
            .FindNavigation(nameof(SharedOwner.Detail))!.TargetEntityType;

        var oracle = await ReadDetailOracleAsync(fixture, shape, detail, audit, cancellationToken);
        await using var waiter = CreateShape(fixture, shape);
        ShapeRead? current = null;
        ShapeRead? admitted = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            var source = Locked(
                host.Set<SharedOwner>(),
                host,
                host.Model.FindEntityType(typeof(SharedOwner))!,
                7,
                s_primaryId);

            admitted = await SharedProjection(source.Where(row => row.Detail.Enabled))
                .SingleOrDefaultAsync(cancellationToken);

            // WHY: The unchanged-enabled case uses only its admitted query before the protection probe.
            // The disabled case separately diagnoses data; that read's lock is not attributed to rejection alone.
            current = enabledAfter
                ? admitted
                : await SharedProjection(source)
                    .SingleOrDefaultAsync(cancellationToken);
        });

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            detail,
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "RV11 unqualified current-read candidate " + shape + "/enabledAfter=" + enabledAfter,
            before,
            after,
            old,
            new
            {
                admitted,
                current,
                oracle,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), old);
        Assert.Equal(
            enabledAfter
                ? "True|2|detail-after"
                : "False|2|detail-after",
            oracle);

        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), admitted);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), current);
        AssertSession(before, after);

        if (owned)
        {
            AssertUnprotectedCandidate(protection);
        }
        else
        {
            AssertProtection(protection, "WriterSplitRows");
        }

        _output.WriteLine(
            "Unqualified writer basis: the normal dependency alias reads old participation/data. "
            + "Physical protection does not make that alias current; a sound current/dependency route is required.");

        AssertClean(fixture, host, audit);
    }

    /// <summary>RV11 pins the known non-TPH FromSql restriction before native execution.</summary>
    [Theory]
    [MemberData(nameof(NonTphCases))]
    public async Task FromSqlRaw_Rv11TptAndTpcRoots_RejectFromSqlBeforeAnyNativeCommand(
        string target,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = CreateShape(
            fixture,
            strategy == "TPT"
                ? ShapeProfile.Tpt
                : ShapeProfile.Tpc);

        var root = host.Model.FindEntityType(typeof(HierarchyNode))!;
        var derived = host.Model.FindEntityType(typeof(MemberNode))!;
        const string sql = """
            SELECT `StorageId`, `GraphId`, `PublicId`, `TenantId`, `Enabled`, `Deleted`, `Version`, `Payload`,
            `MemberNote`
            FROM `WriterHierarchyMembers`
            """;

        using var observation = fixture.Probe.Observe();

        // Act
        var rootError = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = host
                .Set<HierarchyNode>()
                .FromSqlRaw(sql);
        });

        var derivedError = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = host
                .Set<MemberNode>()
                .FromSqlRaw(sql);
        });

        // Assert
        Assert.Equal(strategy, root.GetMappingStrategy());
        Assert.NotEmpty(root.GetDerivedTypes());
        Assert.Null(root.FindDiscriminatorProperty());
        Assert.Null(derived.FindDiscriminatorProperty());
        var rootFailure = Assert.IsType<InvalidOperationException>(rootError);
        var derivedFailure = Assert.IsType<InvalidOperationException>(derivedError);

        Assert.Contains("FromSqlRaw", rootFailure.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain a discriminator", rootFailure.Message, StringComparison.Ordinal);
        Assert.Contains("FromSqlRaw", derivedFailure.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain a discriminator", derivedFailure.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, fixture.Probe.OpenReaders);
        _output.WriteLine("RV11 " + strategy + ": both actual hierarchy DbSets rejected before any SQL.");
    }

    /// <summary>RV12 pins unqualified TEMPTABLE reads and strict physical/MERGE/UNDEFINED controls.</summary>
    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task SingleOrDefaultAsync_Rv12ViewAlgorithmsPinUnqualifiedTemptableAndStrictCurrentProtection_Controls(
        string target,
        string algorithm,
        bool disableDerivedMerge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Views);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await CreateViewsAsync(host, cancellationToken);
        var profile = await OpenShapeSessionAsync(
            host,
            audit,
            disableDerivedMerge
                ? false
                : null,
            cancellationToken);

        var name = ViewEntityName(algorithm);
        var entity = host.Model.FindEntityType(name)!;
        var actualAlgorithm = algorithm == "Physical"
            ? "Physical"
            : await ReadViewAlgorithmAsync(host, audit, entity.GetViewName()!, cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await WriteSentinelAsync(host, cancellationToken);
        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await ViewProjection(
                host
                    .Set<ViewRow>(name)
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7 && row.PublicId == s_primaryId && row.Enabled))
            .SingleAsync(cancellationToken);

        await using (var writer = fixture.CreateContext())
        {
            await writer
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.Payload, "after"),
                    cancellationToken);
        }

        var oracle = await fixture.ReadFreshNodeAsync(7, s_primaryId, cancellationToken);
        await using var waiter = fixture.CreateContext();
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await ViewProjection(
                Locked(host.Set<ViewRow>(name), host, entity, 7, s_primaryId)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken));

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var ownSentinel = await ReadSentinelAsync(host, audit, cancellationToken);
        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter),
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "RV12 "
            + (algorithm == "TEMPTABLE"
                ? "unqualified current-read candidate "
                : "strict control ")
            + algorithm
            + "/stored="
            + actualAlgorithm
            + "/derivedOff="
            + disableDerivedMerge,
            before,
            after,
            old,
            new
            {
                current,
                oracle,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Equal(algorithm, actualAlgorithm);
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "before"), old);
        Assert.Equal(
            algorithm == "TEMPTABLE"
                ? new ShapeRead(101, 7, s_primaryId, true, 1, "before")
                : new ShapeRead(101, 7, s_primaryId, true, 2, "after"),
            current);

        Assert.Equal(
            new WriterReadRow(
                101,
                7,
                s_primaryId,
                1,
                true,
                false,
                2,
                "after"),
            oracle);

        Assert.Equal("shape-host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Equal(
            disableDerivedMerge
                ? "off"
                : OptimizerValue(profile.Original.OptimizerSwitch, "derived_merge"),
            OptimizerValue(profile.Applied.OptimizerSwitch, "derived_merge"));

        AssertSession(before, after);

        if (algorithm == "TEMPTABLE")
        {
            AssertUnprotectedCandidate(protection);
            _output.WriteLine(
                "Unqualified writer basis: TEMPTABLE returns the old row and leaves its base row "
                + "unprotected. A separately proved current/physical protection route remains required.");
        }
        else
        {
            AssertProtection(protection, "WriterNodes");
        }

        AssertClean(fixture, host, audit);
    }

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record ShapeRead(

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long StorageId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long GraphId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        Guid PublicId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool Enabled,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Version,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        string Payload
    );

    private sealed record ProtectionResult(
        WriterLockWaitObservation? Wait,
        Exception? WaitError,
        Exception? CompletionError,
        Exception? RollbackError,
        Exception? DisposeError,
        int? Affected
    );

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record OriginalRead(

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long GraphId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        Guid PublicId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long FromStorageId,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long ToStorageId
    );

    private enum ShapeProfile { Converted, Tph, Split, Owned, Tpt, Tpc, Views }

    /// <summary>Keeps only the specialist's immutable mapping topology in its EF model cache key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ShapeModelCacheKeyFactory : IModelCacheKeyFactory
    {
        /// <inheritdoc />
        public object Create(
            DbContext context,
            bool designTime
        ) => context is ShapeContext shape
            ? (context.GetType(), shape.Profile, designTime)
            : (context.GetType(), designTime);
    }

    private sealed class ShapeContext : DbContext
    {
        public ShapeContext(
            DbContextOptions<ShapeContext> options,
            ShapeProfile profile
        ) : base(options)
        {
            Profile = profile;
        }

        internal ShapeProfile Profile { get; }
        internal long TenantId { get; set; } = 1;

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            switch (Profile)
            {
                case ShapeProfile.Converted:
                    ConfigureConverted(model);
                    break;
                case ShapeProfile.Tph:
                case ShapeProfile.Tpt:
                case ShapeProfile.Tpc:
                    ConfigureHierarchy(model);
                    break;
                case ShapeProfile.Split:
                case ShapeProfile.Owned:
                    ConfigureShared(model);
                    break;
                case ShapeProfile.Views:
                    ConfigureViews(model);
                    break;
                default:
                    throw new InvalidOperationException("The fixture profile is outside its declared model variants.");
            }
        }

        private void ConfigureConverted(
            ModelBuilder model
        )
        {
            var node = model.Entity<ConvertedNode>();
            node
                .ToTable("WriterConvertedNodes")
                .UseStorageEngine("InnoDB")
                .HasCharSet("ascii");

            node.HasKey(row => row.StorageId);
            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.PublicId)
                .HasConversion<GuidToStringConverter>()
                .HasColumnType("char(36)")
                .HasMaxLength(36)
                .IsFixedLength()
                .IsUnicode(false)
                .UseCollation("ascii_bin")
                .ValueGeneratedNever();

            node
                .Property(row => row.Payload)
                .HasMaxLength(512);

            node.HasAlternateKey(row => new
            {
                row.TenantId,
                row.GraphId,
                row.StorageId,
            });

            node
                .HasIndex(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.PublicId,
                })
                .IsUnique();

            node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            node.HasQueryFilter("SoftDelete", row => !row.Deleted);
            var edge = model.Entity<ConvertedEdge>();

            edge
                .ToTable("WriterConvertedEdges")
                .UseStorageEngine("InnoDB");

            edge.HasKey(row => row.StorageId);
            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge
                .HasOne<ConvertedNode>()
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.FromStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            edge
                .HasOne<ConvertedNode>()
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.ToStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }

        private void ConfigureHierarchy(
            ModelBuilder model
        )
        {
            var root = model.Entity<HierarchyNode>();

            root.HasKey(row => row.StorageId);
            root
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            root
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            root
                .Property(row => row.Payload)
                .HasMaxLength(512);

            root.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            root.HasQueryFilter("SoftDelete", row => !row.Deleted);
            model
                .Entity<MemberNode>()
                .Property(row => row.MemberNote)
                .HasMaxLength(512);

            model
                .Entity<OtherNode>()
                .Property(row => row.OtherNote)
                .HasMaxLength(512);

            if (Profile is ShapeProfile.Tph)
            {
                root
                    .UseTphMappingStrategy()
                    .ToTable("WriterHierarchyRows")
                    .UseStorageEngine("InnoDB");

                root
                    .HasDiscriminator<string>("Kind")
                    .HasValue<HierarchyNode>("base")
                    .HasValue<MemberNode>("member")
                    .HasValue<OtherNode>("other");

                root
                    .Property<string>("Kind")
                    .HasMaxLength(16);
            }
            else
            {
                if (Profile is ShapeProfile.Tpt)
                {
                    root.UseTptMappingStrategy();
                }
                else
                {
                    root.UseTpcMappingStrategy();
                }

                root
                    .ToTable("WriterHierarchyBase")
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<MemberNode>()
                    .ToTable("WriterHierarchyMembers")
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<OtherNode>()
                    .ToTable("WriterHierarchyOthers")
                    .UseStorageEngine("InnoDB");
            }
        }

        private void ConfigureShared(
            ModelBuilder model
        )
        {
            var root = model.Entity<SharedOwner>();

            root
                .ToTable(
                    Profile is ShapeProfile.Owned
                        ? "WriterOwnedOwners"
                        : "WriterSplitRows")
                .UseStorageEngine("InnoDB");

            root.HasKey(row => row.StorageId);
            root
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            root
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            root
                .Property(row => row.Payload)
                .HasMaxLength(512);

            root.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            root.HasQueryFilter("SoftDelete", row => !row.Deleted);

            if (Profile is ShapeProfile.Owned)
            {
                root.OwnsOne(
                    row => row.Detail,
                    detail =>
                    {
                        detail.ToTable("WriterOwnedDetails");
                        detail
                            .WithOwner()
                            .HasForeignKey(row => row.StorageId);

                        detail.HasKey(row => row.StorageId);
                        detail
                            .Property(row => row.StorageId)
                            .ValueGeneratedNever();

                        detail
                            .Property(row => row.Enabled)
                            .HasColumnName("DetailEnabled");

                        detail
                            .Property(row => row.Version)
                            .HasColumnName("DetailVersion");

                        detail
                            .Property(row => row.Payload)
                            .HasColumnName("DetailPayload")
                            .HasMaxLength(512);
                    });
            }
            else
            {
                var detail = model.Entity<SharedDetail>();

                detail
                    .ToTable("WriterSplitRows")
                    .UseStorageEngine("InnoDB");

                detail.HasKey(row => row.StorageId);
                detail
                    .Property(row => row.StorageId)
                    .ValueGeneratedNever();

                detail
                    .Property(row => row.Enabled)
                    .HasColumnName("DetailEnabled");

                detail
                    .Property(row => row.Version)
                    .HasColumnName("DetailVersion");

                detail
                    .Property(row => row.Payload)
                    .HasColumnName("DetailPayload")
                    .HasMaxLength(512);

                root
                    .HasOne(row => row.Detail)
                    .WithOne()
                    .HasForeignKey<SharedDetail>(row => row.StorageId);
            }

            root
                .Navigation(row => row.Detail)
                .IsRequired();
        }

        private void ConfigureViews(
            ModelBuilder model
        )
        {
            foreach (var algorithm in new[] { "Physical", "MERGE", "TEMPTABLE", "UNDEFINED" })
            {
                var row = model.SharedTypeEntity<ViewRow>(ViewEntityName(algorithm));

                if (algorithm == "Physical")
                {
                    row.ToTable("WriterNodes");
                }
                else
                {
                    row.ToView("WriterShape" + algorithm);
                }

                row.HasKey(value => value.StorageId);
                row
                    .Property(value => value.StorageId)
                    .ValueGeneratedNever();

                row
                    .Property(value => value.PublicId)
                    .ValueGeneratedNever();

                row
                    .Property(value => value.Payload)
                    .HasMaxLength(512);

                row.HasQueryFilter("Tenant", value => value.TenantId == TenantId);
                row.HasQueryFilter("SoftDelete", value => !value.Deleted);
            }
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedNode : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long TenantId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public bool Enabled { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedEdge
    {
        public long StorageId { get; set; }
        public long TenantId { get; set; }
        public long GraphId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private class HierarchyNode : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public long TenantId { get; set; }
        public bool Enabled { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MemberNode : HierarchyNode
    {
        public string MemberNote { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OtherNode : HierarchyNode
    {
        public string OtherNote { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SharedOwner : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public long TenantId { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
        public SharedDetail Detail { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SharedDetail : INativeHostEntity
    {
        public long StorageId { get; set; }
        public bool Enabled { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private sealed class ViewRow : INativeHostEntity
    {
        public long StorageId { get; init; }
        public long GraphId { get; init; }
        public Guid PublicId { get; init; }
        public long TenantId { get; init; }
        public bool Enabled { get; init; }
        public bool Deleted { get; init; }
        public long Version { get; init; }
        public string Payload { get; init; } = string.Empty;
    }
}
