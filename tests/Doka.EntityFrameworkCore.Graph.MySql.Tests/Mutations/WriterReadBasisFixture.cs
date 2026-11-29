namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Owns one fixed native database for read-basis experiments, without a production writer.</summary>
internal sealed class WriterReadBasisFixture : IAsyncDisposable
{
    internal static readonly Guid PrimaryNodeId = new("11111111-1111-1111-1111-111111111111");
    internal static readonly Guid SecondaryNodeId = new("22222222-2222-2222-2222-222222222222");
    internal static readonly Guid DisabledNodeId = new("33333333-3333-3333-3333-333333333333");
    internal static readonly Guid DeletedNodeId = new("44444444-4444-4444-4444-444444444444");
    internal static readonly Guid OtherTenantNodeId = new("55555555-5555-5555-5555-555555555555");
    internal static readonly Guid InsertedNodeId = new("66666666-6666-6666-6666-666666666666");

    private static readonly string[] s_nodeColumns =
    [
        nameof(WriterReadNode.StorageId), nameof(WriterReadNode.GraphId), nameof(WriterReadNode.PublicId),
        nameof(WriterReadNode.TenantId), nameof(WriterReadNode.Enabled), nameof(WriterReadNode.Deleted),
        nameof(WriterReadNode.Version), nameof(WriterReadNode.Payload),
    ];

    private WriterReadBasisFixture(
        NativeDatabase database
    )
    {
        Database = database;
    }

    internal NativeDatabase Database { get; }
    internal NativeCommandProbe Probe => Database.Probe;

    public ValueTask DisposeAsync() => Database.DisposeAsync();

    /// <summary>Creates fixed physical schema and committed literals on an existing pinned fixture server.</summary>
    internal static async Task<WriterReadBasisFixture> CreateAsync(
        GraphDatabaseFixture servers,
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await servers.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fixture = new WriterReadBasisFixture(database);

        try
        {
            await fixture.SeedAsync(cancellationToken);

            return fixture;
        }
        catch (Exception primary)
        {
            try
            {
                await fixture.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    /// <summary>Creates a caller-owned context; only immutable model profiles enter its cache key.</summary>
    internal WriterReadBasisContext CreateContext(
        long tenant = 1,
        WriterReadFilterProfile filters = WriterReadFilterProfile.Flat
    )
    {
        var builder = new DbContextOptionsBuilder<WriterReadBasisContext>();
        Database.ConfigureOptions(
            builder,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        return new WriterReadBasisContext(builder.Options, filters)
        {
            TenantId = tenant,
            NativeLockObservationGate = Database.NativeLockObservationGate,
        };
    }

    /// <summary>Returns an ordinary identity-bounded root; EF retains all applicable model filters.</summary>
    internal static IQueryable<WriterReadNode> OrdinaryRoot(
        WriterReadBasisContext context,
        long graph,
        Guid node
    ) => context
        .Nodes
        .AsNoTracking()
        .IgnoreAutoIncludes()
        .Where(row => row.GraphId == graph && row.PublicId == node);

    /// <summary>Returns a physical locking root, leaving source and global predicate composition to EF.</summary>
    internal static IQueryable<WriterReadNode> CurrentRoot(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        WriterReadLock locking
    ) => context
        .Nodes

        // WHY: The callee only reads this params array; nothing is stored into it.
        // ReSharper disable once CoVariantArrayConversion
        .FromSqlRaw(NodeSql(context, locking), NodeParameters(context, graph, node))
        .AsNoTracking()
        .IgnoreAutoIncludes();

    /// <summary>Uses the actual named shared DbSet, rather than reconstructing it from its CLR type.</summary>
    internal static IQueryable<WriterReadNamedNode> CurrentNamedRoot(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        WriterReadLock locking
    ) => context
        .NamedNodes()
        .FromSqlRaw(
            NodeSql(context, locking, named: true),

            // WHY: The callee only reads this params array; nothing is stored into it.
            // ReSharper disable once CoVariantArrayConversion
            NodeParameters(context, graph, node, named: true))
        .AsNoTracking()
        .IgnoreAutoIncludes();

    /// <summary>Projects mapped scalars, including an unindexed payload, without constructing host entities.</summary>
    internal static IQueryable<WriterReadRow> ProjectNodes(
        IQueryable<WriterReadNode> root
    ) => root.Select(row => new WriterReadRow(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.TenantId,
        row.Enabled,
        row.Deleted,
        row.Version,
        row.Payload));

    /// <summary>Projects the separately named flat mapping through the same scalar observation shape.</summary>
    internal static IQueryable<WriterReadRow> ProjectNodes(
        IQueryable<WriterReadNamedNode> root
    ) => root.Select(row => new WriterReadRow(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.TenantId,
        row.Enabled,
        row.Deleted,
        row.Version,
        row.Payload));

    /// <summary>Builds this fixed physical identity SELECT without exporting SQL or copying EF filters.</summary>
    internal static string NodeSql(
        WriterReadBasisContext context,
        WriterReadLock locking,
        bool named = false,
        bool keyOnly = false
    )
    {
        var entity = NodeMetadata(context, named);
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var sql = context.GetService<ISqlGenerationHelper>();
        var projection = keyOnly
            ? [nameof(WriterReadNode.StorageId)]
            : s_nodeColumns;

        var columns = string.Join(
            ", ",
            projection.Select(name => $$"""
                n.{{
                    sql.DelimitIdentifier(entity.FindProperty(name)!.GetColumnName(table)!)
                }}
                """));

        var graph = sql.DelimitIdentifier(entity.FindProperty(nameof(WriterReadNode.GraphId))!.GetColumnName(table)!);
        var node = sql.DelimitIdentifier(entity.FindProperty(nameof(WriterReadNode.PublicId))!.GetColumnName(table)!);

        return $$"""
            SELECT {{columns}} FROM {{sql.DelimitIdentifier(table.Name, table.Schema)}} AS n
            WHERE n.{{graph}} = @graph AND n.{{node}} = @node{{LockClause(locking)}}
            """;
    }

    /// <summary>Creates actual provider DbParameters from the selected root's native property mappings.</summary>
    internal static DbParameter[] NodeParameters(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        bool named = false
    )
    {
        var entity = NodeMetadata(context, named);
        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        return
        [
            entity.FindProperty(nameof(WriterReadNode.GraphId))!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "graph", graph, false),
            entity.FindProperty(nameof(WriterReadNode.PublicId))!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "node", node, false),
        ];
    }

    /// <summary>Reads one physical row directly, optionally through an independent derived-table control.</summary>
    internal static async Task<WriterReadRow?> ReadNativeNodeAsync(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        WriterReadLock locking,
        CancellationToken cancellationToken,
        bool derived = false,
        bool named = false
    )
    {
        await using var command = NodeCommand(context, graph, node, locking, named, keyOnly: false);

        if (derived)
        {
            var entity = NodeMetadata(context, named);
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var sql = context.GetService<ISqlGenerationHelper>();
            var columns = string.Join(
                ", ",
                s_nodeColumns.Select(name => $$"""
                    q.{{
                        sql.DelimitIdentifier(entity.FindProperty(name)!.GetColumnName(table)!)
                    }}
                    """));

            command.CommandText = $$"""SELECT {{columns}} FROM ({{command.CommandText}}) AS q""";
        }

        context.RecordNative(command, "reader");
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        context.NativeReaderOpened();

        try
        {
            await using (reader)
            {
                if (!await reader.ReadAsync(cancellationToken))
                {
                    return null;
                }

                var row = new WriterReadRow(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetGuid(2),
                    reader.GetInt64(3),
                    reader.GetBoolean(4),
                    reader.GetBoolean(5),
                    reader.GetInt64(6),
                    reader.GetString(7));

                if (await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException(
                        "The fixed complete native identity returned multiple physical rows.");
                }

                return row;
            }
        }
        finally
        {
            context.NativeReaderClosed();
        }
    }

    /// <summary>Locks only the physical locator for the explicit lock-then-ordinary-read negative control.</summary>
    internal static async Task<long?> LockPhysicalKeyAsync(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        WriterReadLock locking,
        CancellationToken cancellationToken
    )
    {
        await using var command = NodeCommand(context, graph, node, locking, named: false, keyOnly: true);
        context.RecordNative(command, "scalar");
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return result is null or DBNull
            ? null
            : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Opens a dedicated nonpooled test connection and explicitly configures its profile before any Host transaction.
    /// </summary>
    internal static async Task<WriterOwnedSessionProfile> OpenOwnedSessionAsync(
        WriterReadBasisContext context,
        WriterSnapshotProfile snapshot,
        CancellationToken cancellationToken,
        IsolationLevel? isolation = null,
        bool? derivedMerge = null
    )
    {
        if (snapshot is not (WriterSnapshotProfile.Default or WriterSnapshotProfile.Off or WriterSnapshotProfile.On))
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot));
        }

        if (context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Select the owned test session profile before the Host transaction.");
        }

        await context.Database.OpenConnectionAsync(cancellationToken);
        var original = await ReadSessionAsync(context, cancellationToken);

        if (original.InTransaction)
        {
            throw new InvalidOperationException("The owned test session already has an unbound native transaction.");
        }

        if (!original.IsMariaDb
            && snapshot is WriterSnapshotProfile.On)
        {
            // WHY: Retain the explicit profile case as a real native negative control. Its subsequent
            // locking operation exercises MySQL's current-read route instead of inventing MariaDB state.
            var unsupported = await Record.ExceptionAsync(() => ExecuteSettingAsync(
                context,
                "SET SESSION innodb_snapshot_isolation = 1",
                cancellationToken));

            Assert.Equal(
                1193,
                Assert.IsType<MySqlException>(unsupported)
                    .Number);

            Assert.False(original.SnapshotIsolation);
        }

        if (original.IsMariaDb
            && snapshot is not WriterSnapshotProfile.Default)
        {
            await ExecuteSettingAsync(
                context,
                $$"""
                SET SESSION innodb_snapshot_isolation =
                {{(snapshot is WriterSnapshotProfile.On ? "1" : "0")}}
                """,
                cancellationToken);
        }

        if (isolation is { } selected)
        {
            await ExecuteSettingAsync(
                context,
                $$"""SET SESSION TRANSACTION ISOLATION LEVEL {{IsolationSql(selected)}}""",
                cancellationToken);
        }

        if (derivedMerge is { } merge)
        {
            await ExecuteSettingAsync(
                context,
                $$"""
                SET SESSION optimizer_switch = 'derived_merge={{(merge ? "on'" : "off'")}}
                """,
                cancellationToken);
        }

        var applied = await ReadSessionAsync(context, cancellationToken);

        return new WriterOwnedSessionProfile(original, applied);
    }

    /// <summary>Restores explicitly configured owned-session fields after the Host ended its transaction.</summary>
    internal static async Task RestoreOwnedSessionAsync(
        WriterReadBasisContext context,
        WriterOwnedSessionProfile profile,
        CancellationToken cancellationToken
    )
    {
        var current = await ReadSessionAsync(context, cancellationToken);

        if (context.Database.CurrentTransaction is not null
            || current.InTransaction)
        {
            throw new InvalidOperationException("End the Host transaction before restoring owned test session fields.");
        }

        if (!ReferenceEquals(current.Connection, profile.Applied.Connection)
            || current.ConnectionId != profile.Applied.ConnectionId)
        {
            throw new InvalidOperationException("The configured owned native session was replaced.");
        }

        if (profile.Original.IsMariaDb)
        {
            await ExecuteSettingAsync(
                context,
                $$"""
                SET SESSION innodb_snapshot_isolation = {{(profile.Original.SnapshotIsolation ? "1" : "0")}}
                """,
                cancellationToken);
        }

        await ExecuteSettingAsync(
            context,
            $$"""
            SET SESSION TRANSACTION ISOLATION LEVEL {{
                IsolationSql(ParseIsolation(profile.Original.SessionIsolation))
            }}
            """,
            cancellationToken);

        await using var command = Command(context, "SET SESSION optimizer_switch = @optimizer");
        var parameter = command.CreateParameter();
        parameter.ParameterName = "optimizer";
        parameter.DbType = DbType.String;
        parameter.Value = profile.Original.OptimizerSwitch;
        command.Parameters.Add(parameter);
        context.RecordNative(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Observes session variables only, without visiting an InnoDB data table to pin a read view.</summary>
    internal static Task<WriterSessionFacts> ReadSessionAsync(
        WriterReadBasisContext context,
        CancellationToken cancellationToken
    ) => ReadSessionAsync(context, context, cancellationToken);

    /// <summary>Shares the same native facts for alternate source-shape contexts and their audit owner.</summary>
    internal static async Task<WriterSessionFacts> ReadSessionAsync(
        DbContext context,
        WriterReadBasisContext audit,
        CancellationToken cancellationToken
    )
    {
        var mariaDb = MySqlTestSessionFacts.IsMariaDb(context);
        var active = !mariaDb
            && await MySqlTestSessionFacts.ReadTransactionActiveAsync(
                context,
                cancellationToken,
                audit.RecordNative);

        await using var command = Command(context, MySqlTestSessionFacts.SessionSql(context));
        audit.RecordNative(command, "reader");
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        audit.NativeReaderOpened();

        try
        {
            await using (reader)
            {
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException("The native session-facts SELECT returned no row.");
                }

                var transaction = context.Database.CurrentTransaction;

                return new WriterSessionFacts(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetBoolean(2),
                    reader.GetBoolean(3),
                    reader.GetString(4),
                    mariaDb
                        ? reader.GetBoolean(5)
                        : active,
                    reader.GetInt64(6),
                    context.ContextId,
                    context.Database.GetDbConnection(),
                    transaction?.TransactionId,
                    transaction?.GetDbTransaction(),
                    context
                        .ChangeTracker
                        .Entries()
                        .Count());
            }
        }
        finally
        {
            audit.NativeReaderClosed();
        }
    }

    /// <summary>Observes an actual InnoDB wait edge on a separate, already open diagnostic session.</summary>
    internal static async Task<WriterLockWaitObservation?> ReadLockWaitAsync(
        WriterReadBasisContext observer,
        long waitingThreadId,
        long blockingThreadId,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(waitingThreadId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockingThreadId);
        var connection = (MySqlConnection)observer.Database.GetDbConnection();

        if (waitingThreadId == blockingThreadId
            || connection.ServerThread == waitingThreadId
            || connection.ServerThread == blockingThreadId
            || observer.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Observe the distinct holder/waiter from an independent session.");
        }

        var gate = observer.NativeLockObservationGate
            ?? throw new InvalidOperationException("The observer has no fixture-owned native server diagnostic gate.");

        if (!MySqlTestSessionFacts.IsMariaDb(observer))
        {
            // WHY: MySQL reads live performance_schema lock rows rather than the cached INNODB_TRX view.
            return await ReadLockWaitCoreAsync(observer, waitingThreadId, blockingThreadId, cancellationToken);
        }

        return await MySqlTestSessionFacts.ReadLockObservationAsync(
            gate,
            currentCancellationToken =>
                ReadLockWaitCoreAsync(observer, waitingThreadId, blockingThreadId, currentCancellationToken),
            cancellationToken);
    }

    private static async Task<WriterLockWaitObservation?> ReadLockWaitCoreAsync(
        WriterReadBasisContext observer,
        long waitingThreadId,
        long blockingThreadId,
        CancellationToken cancellationToken
    )
    {
        var sql = MySqlTestSessionFacts.IsMariaDb(observer)
            ? """
            SELECT r.TRX_MYSQL_THREAD_ID, b.TRX_MYSQL_THREAD_ID, CAST(r.TRX_ID AS CHAR), CAST(b.TRX_ID AS
            CHAR), r.TRX_STATE, b.TRX_STATE, r.TRX_QUERY, b.TRX_QUERY, rl.LOCK_MODE, rl.LOCK_TYPE,
            rl.LOCK_TABLE, rl.LOCK_INDEX, rl.LOCK_DATA, bl.LOCK_MODE, bl.LOCK_TYPE, bl.LOCK_TABLE,
            bl.LOCK_INDEX, bl.LOCK_DATA FROM information_schema.INNODB_LOCK_WAITS AS w
            JOIN information_schema.INNODB_TRX AS r ON r.TRX_ID = w.REQUESTING_TRX_ID
            JOIN information_schema.INNODB_TRX AS b ON b.TRX_ID = w.BLOCKING_TRX_ID
            JOIN information_schema.INNODB_LOCKS AS rl ON rl.LOCK_ID = w.REQUESTED_LOCK_ID AND
            rl.LOCK_TRX_ID = r.TRX_ID
            JOIN information_schema.INNODB_LOCKS AS bl ON bl.LOCK_ID = w.BLOCKING_LOCK_ID AND bl.LOCK_TRX_ID
            = b.TRX_ID WHERE r.TRX_MYSQL_THREAD_ID = @waiting AND b.TRX_MYSQL_THREAD_ID = @blocking
            """
            : """
            SELECT rt.PROCESSLIST_ID,bt.PROCESSLIST_ID,CAST(rl.ENGINE_TRANSACTION_ID AS CHAR),
            CAST(bl.ENGINE_TRANSACTION_ID AS CHAR),CASE WHEN rl.LOCK_STATUS='WAITING' THEN 'LOCK WAIT' ELSE
            rl.LOCK_STATUS END,bl.LOCK_STATUS,rt.PROCESSLIST_INFO,bt.PROCESSLIST_INFO,rl.LOCK_MODE,
            rl.LOCK_TYPE,CONCAT('`',rl.OBJECT_SCHEMA,'`.`',rl.OBJECT_NAME,'`'),rl.INDEX_NAME,rl.LOCK_DATA,
            bl.LOCK_MODE,bl.LOCK_TYPE,CONCAT('`',bl.OBJECT_SCHEMA,'`.`',bl.OBJECT_NAME,'`'),bl.INDEX_NAME,
            bl.LOCK_DATA FROM performance_schema.data_lock_waits AS w
            JOIN performance_schema.data_locks AS rl ON rl.ENGINE_LOCK_ID=w.REQUESTING_ENGINE_LOCK_ID AND
            rl.ENGINE=w.ENGINE
            JOIN performance_schema.data_locks AS bl ON bl.ENGINE_LOCK_ID=w.BLOCKING_ENGINE_LOCK_ID AND
            bl.ENGINE=w.ENGINE JOIN performance_schema.threads AS rt ON rt.THREAD_ID=rl.THREAD_ID
            JOIN performance_schema.threads AS bt ON bt.THREAD_ID=bl.THREAD_ID
            WHERE rt.PROCESSLIST_ID=@waiting AND bt.PROCESSLIST_ID=@blocking
            """;

        await using var command = Command(observer, sql);
        AddThreadParameter(command, "waiting", waitingThreadId);
        AddThreadParameter(command, "blocking", blockingThreadId);
        observer.RecordNative(command, "reader");
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        observer.NativeReaderOpened();

        try
        {
            await using (reader)
            {
                if (!await reader.ReadAsync(cancellationToken))
                {
                    return null;
                }

                var waitingState = reader.GetString(4);

                if (!string.Equals(waitingState, "LOCK WAIT", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The native wait edge has no LOCK WAIT transaction state.");
                }

                // WHY: LOCK_ID has no stable encoding, and LOCK_DATA may legitimately be NULL.
                // Retain factual modes/locations; neither absence of key text nor ID formatting is a failed lock.
                return new WriterLockWaitObservation(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    waitingState,
                    reader.GetString(5),
                    NullableString(reader, 6),
                    NullableString(reader, 7),
                    new WriterNativeLockFacts(
                        reader.GetString(8),
                        reader.GetString(9),
                        reader.GetString(10),
                        NullableString(reader, 11),
                        NullableString(reader, 12)),
                    new WriterNativeLockFacts(
                        reader.GetString(13),
                        reader.GetString(14),
                        reader.GetString(15),
                        NullableString(reader, 16),
                        NullableString(reader, 17)));
            }
        }
        finally
        {
            observer.NativeReaderClosed();
        }
    }

    /// <summary>Requires an actual wait with a pending competing task and a caller-provided watchdog.</summary>
    internal static async Task<WriterLockWaitObservation> WaitForLockAsync(
        WriterReadBasisContext observer,
        Task waiter,
        long waitingThreadId,
        long blockingThreadId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(waiter);

        while (true)
        {
            await RequirePendingWaiterAsync(waiter, operationCancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var observation = await ReadLockWaitAsync(observer, waitingThreadId, blockingThreadId, cancellationToken);
            await RequirePendingWaiterAsync(waiter, operationCancellationToken: cancellationToken);

            if (observation is not null)
            {
                return observation;
            }
        }
    }

    /// <summary>Reads committed physical values from a fresh test oracle without Host filter assumptions.</summary>
    internal async Task<WriterReadRow?> ReadFreshNodeAsync(
        long graph,
        Guid node,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext();
        await OpenOwnedSessionAsync(context, WriterSnapshotProfile.Default, cancellationToken);

        return await ReadNativeNodeAsync(context, graph, node, WriterReadLock.None, cancellationToken);
    }

    /// <summary>Observes a committed sentinel independently of the Host's client transaction object.</summary>
    internal async Task<string?> ReadFreshSentinelAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext();

        return await context
            .Sentinels
            .AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => row.Value)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Returns the fixed root's exact runtime metadata for native facets and parameter assertions.</summary>
    internal static IEntityType NodeMetadata(
        WriterReadBasisContext context,
        bool named = false
    ) => named
        ? context.Model.FindEntityType(WriterReadBasisContext.NamedNodeEntityName)!
        : context.Model.FindEntityType(typeof(WriterReadNode))!;

    private async Task SeedAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var rows = new[]
        {
            new WriterReadNode
            {
                StorageId = 101,
                GraphId = 7,
                PublicId = PrimaryNodeId,
                TenantId = 1,
                Enabled = true,
                Version = 1,
                Payload = "before",
            },
            new WriterReadNode
            {
                StorageId = 102,
                GraphId = 7,
                PublicId = SecondaryNodeId,
                TenantId = 1,
                Enabled = true,
                Version = 1,
                Payload = "second-before",
            },
            new WriterReadNode
            {
                StorageId = 103,
                GraphId = 7,
                PublicId = DisabledNodeId,
                TenantId = 1,
                Enabled = false,
                Version = 1,
                Payload = "disabled-before",
            },
            new WriterReadNode
            {
                StorageId = 104,
                GraphId = 7,
                PublicId = DeletedNodeId,
                TenantId = 1,
                Enabled = true,
                Deleted = true,
                Version = 1,
                Payload = "deleted-before",
            },
            new WriterReadNode
            {
                StorageId = 105,
                GraphId = 7,
                PublicId = OtherTenantNodeId,
                TenantId = 2,
                Enabled = true,
                Version = 1,
                Payload = "tenant-two-before",
            },
            new WriterReadNode
            {
                StorageId = 801,
                GraphId = 8,
                PublicId = PrimaryNodeId,
                TenantId = 1,
                Enabled = true,
                Version = 1,
                Payload = "other-scope",
            },
        };

        context.Nodes.AddRange(rows);

        foreach (var row in rows)
        {
            context
                .NamedNodes()
                .Add(
                    new WriterReadNamedNode
                    {
                        StorageId = row.StorageId,
                        GraphId = row.GraphId,
                        PublicId = row.PublicId,
                        TenantId = row.TenantId,
                        Enabled = row.Enabled,
                        Deleted = row.Deleted,
                        Version = row.Version,
                        Payload = row.Payload,
                    });
        }

        context.Rules.AddRange(
            new WriterReadRule
            {
                StorageId = 1001,
                GraphId = 7,
                NodeStorageId = 101,
                TenantId = 1,
                Enabled = true,
                Version = 1,
                Payload = "rule-before",
            },
            new WriterReadRule
            {
                StorageId = 1002,
                GraphId = 7,
                NodeStorageId = 102,
                TenantId = 1,
                Enabled = false,
                Version = 1,
                Payload = "rule-disabled-before",
            });

        context.Edges.Add(
            new WriterReadEdge
            {
                StorageId = 201,
                GraphId = 7,
                PublicId = new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                FromStorageId = 101,
                ToStorageId = 102,
                TenantId = 1,
                Enabled = true,
                Version = 1,
                Payload = "edge-before",
            });

        context.Sentinels.AddRange(
            new WriterReadSentinel
            {
                Id = 1,
                Value = "committed-before",
            },
            new WriterReadSentinel
            {
                Id = 2,
                Value = "barrier-before",
            });

        await context.SaveChangesAsync(cancellationToken);
    }

    private static DbCommand NodeCommand(
        WriterReadBasisContext context,
        long graph,
        Guid node,
        WriterReadLock locking,
        bool named,
        bool keyOnly
    )
    {
        if (locking is not WriterReadLock.None
            && context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The native locking control requires an explicit Host transaction.");
        }

        var command = Command(context, NodeSql(context, locking, named, keyOnly));

        foreach (var parameter in NodeParameters(context, graph, node, named))
        {
            command.Parameters.Add(parameter);
        }

        return command;
    }

    private static DbCommand Command(
        DbContext context,
        string sql
    )
    {
        var connection = context.Database.GetDbConnection();

        if (connection.State is not ConnectionState.Open)
        {
            throw new InvalidOperationException("Open the owned test session explicitly before native observations.");
        }

        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        return command;
    }

    private static void AddThreadParameter(
        DbCommand command,
        string name,
        long threadId
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.UInt64;
        parameter.Value = (ulong)threadId;
        command.Parameters.Add(parameter);
    }

    private static string? NullableString(
        DbDataReader reader,
        int ordinal
    ) => reader.IsDBNull(ordinal)
        ? null
        : reader.GetString(ordinal);

    private static async Task RequirePendingWaiterAsync(
        Task waiter,
        CancellationToken operationCancellationToken
    )
    {
        if (!waiter.IsCompleted)
        {
            operationCancellationToken.ThrowIfCancellationRequested();

            return;
        }

        // WHY: Await preserves the original native fault or cancellation rather than replacing it with a timeout.
        await waiter;

        throw new InvalidOperationException("The competing task completed successfully before a native wait proof.");
    }

    private static async Task ExecuteSettingAsync(
        WriterReadBasisContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, sql);
        context.RecordNative(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string LockClause(
        WriterReadLock locking
    ) => locking switch
    {
        WriterReadLock.None => string.Empty,
        WriterReadLock.Share => " LOCK IN SHARE MODE",
        WriterReadLock.Update => " FOR UPDATE",
        _ => throw new ArgumentOutOfRangeException(nameof(locking)),
    };

    private static string IsolationSql(
        IsolationLevel isolation
    ) => isolation switch
    {
        IsolationLevel.ReadUncommitted => "READ UNCOMMITTED",
        IsolationLevel.ReadCommitted => "READ COMMITTED",
        IsolationLevel.RepeatableRead => "REPEATABLE READ",
        IsolationLevel.Serializable => "SERIALIZABLE",

        // WHY: This fixture emits only the four qualified native isolation levels, never ambient/snapshot modes.
        IsolationLevel.Unspecified or IsolationLevel.Chaos or IsolationLevel.Snapshot
            => throw new ArgumentOutOfRangeException(nameof(isolation)),
        _ => throw new ArgumentOutOfRangeException(nameof(isolation)),
    };

    private static IsolationLevel ParseIsolation(
        string value
    ) => value.ToUpperInvariant() switch
    {
        "READ-UNCOMMITTED" => IsolationLevel.ReadUncommitted,
        "READ-COMMITTED" => IsolationLevel.ReadCommitted,
        "REPEATABLE-READ" => IsolationLevel.RepeatableRead,
        "SERIALIZABLE" => IsolationLevel.Serializable,
        _ => throw new InvalidOperationException("The native session reported an unexpected isolation value."),
    };
}

/// <summary>Selects only the fixed node filter dependency used by RV-08.</summary>
public enum WriterReadFilterProfile
{
    /// <summary>Uses only ordinary tenant and soft-delete named filters.</summary>
    Flat,

    /// <summary>Adds a named filter containing an independent Rules DbSet EXISTS.</summary>
    GlobalRules,

    /// <summary>Adds a named filter containing the real Rules navigation EXISTS.</summary>
    NavigationRules,
}

/// <summary>Selects the explicit native snapshot profile of a dedicated test session.</summary>
internal enum WriterSnapshotProfile { Default, Off, On }

/// <summary>Selects one fixed direct or mapped locking-control clause.</summary>
internal enum WriterReadLock { None, Share, Update }

/// <summary>Retains narrow stored values without materializing a tracked host entity.</summary>

// WHY: These positions mirror the native and EF projections that fill the row; removing them changes both queries.
// ReSharper disable NotAccessedPositionalProperty.Global
internal sealed record WriterReadRow(
    long StorageId,
    long GraphId,
    Guid PublicId,
    long TenantId,
    bool Enabled,
    bool Deleted,
    long Version,
    string Payload
);

// ReSharper restore NotAccessedPositionalProperty.Global

/// <summary>Records session variables and client/native identities without querying an InnoDB data table.</summary>
internal sealed record WriterSessionFacts(
    string Version,
    string SessionIsolation,
    bool Autocommit,
    bool SnapshotIsolation,
    string OptimizerSwitch,
    bool InTransaction,
    long ConnectionId,
    DbContextId ContextRental,
    DbConnection Connection,
    Guid? TransactionId,
    DbTransaction? NativeTransaction,
    int TrackedEntries
)
{
    /// <summary>Gets whether the observed native version supports the MariaDB strict-snapshot option.</summary>
    internal bool IsMariaDb => Version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Retains actual original/applied settings for explicit owned-session restoration.</summary>
internal sealed record WriterOwnedSessionProfile(
    WriterSessionFacts Original,
    WriterSessionFacts Applied
);

/// <summary>Retains one actual requesting/blocking transaction edge without depending on lock-ID encoding.</summary>

// WHY: These positions mirror the probe's SQL projection; removing them changes the native query.
// ReSharper disable NotAccessedPositionalProperty.Global
internal sealed record WriterLockWaitObservation(
    long WaitingThreadId,
    long BlockingThreadId,
    string WaitingTransactionId,
    string BlockingTransactionId,
    string WaitingState,
    string BlockingState,
    string? WaitingQuery,
    string? BlockingQuery,
    WriterNativeLockFacts Requested,
    WriterNativeLockFacts Blocking
);

// ReSharper restore NotAccessedPositionalProperty.Global

/// <summary>Retains native lock mode/type/location, including legitimate nullable index or key text.</summary>
internal sealed record WriterNativeLockFacts(
    string Mode,
    string Type,
    string Table,
    string? Index,
    string? Data
);

/// <summary>Declares the fixed physical roots and leaves all filter semantics to ordinary EF.</summary>
public sealed class WriterReadBasisContext : DbContext
{
    internal const string NamedNodeEntityName = "WriterRead.NamedNode";
    private readonly List<NativeCommandObservation> _nativeCommands = [];
    private readonly Lock _nativeGate = new();
    private int _nativeOpenReaders;

    /// <summary>Creates a context with immutable filter topology and runtime tenants outside the model key.</summary>
    public WriterReadBasisContext(
        DbContextOptions<WriterReadBasisContext> options,
        WriterReadFilterProfile filters
    ) : base(options)
    {
        FilterProfile = filters;
    }

    /// <summary>Gets the immutable filter topology used by the model cache factory.</summary>
    public WriterReadFilterProfile FilterProfile { get; }

    /// <summary>Gets or sets the tenant for the next ordinary EF execution.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets the real typed flat node root.</summary>
    public DbSet<WriterReadNode> Nodes => Set<WriterReadNode>();

    /// <summary>Gets the independent rule root with its own normal named filters.</summary>
    public DbSet<WriterReadRule> Rules => Set<WriterReadRule>();

    /// <summary>Gets real host edges with long physical endpoint FKs.</summary>
    public DbSet<WriterReadEdge> Edges => Set<WriterReadEdge>();

    /// <summary>Gets independent host sentinels and barrier rows without graph filters.</summary>
    public DbSet<WriterReadSentinel> Sentinels => Set<WriterReadSentinel>();

    /// <summary>Gets the runtime server-owned gate, which is independent of the EF model and query cache.</summary>
    internal SemaphoreSlim? NativeLockObservationGate { get; init; }

    /// <summary>Gets the actual currently open readers owned by these direct ADO controls.</summary>
    internal int NativeOpenReaders => Volatile.Read(ref _nativeOpenReaders);

    internal IReadOnlyList<NativeCommandObservation> NativeCommands
    {
        get
        {
            lock (_nativeGate)
            {
                return _nativeCommands.ToArray();
            }
        }
    }

    /// <summary>Gets the separately named root without a DbSet property that could discover an ordinary root.</summary>
    public DbSet<WriterReadNamedNode> NamedNodes() => Set<WriterReadNamedNode>(NamedNodeEntityName);

    internal void NativeReaderOpened() => Interlocked.Increment(ref _nativeOpenReaders);
    internal void NativeReaderClosed() => Interlocked.Decrement(ref _nativeOpenReaders);

    /// <summary>Records direct controls separately because raw ADO commands do not enter EF interceptors.</summary>
    internal void RecordNative(
        DbCommand command,
        string kind
    )
    {
        var parameters = command
            .Parameters
            .Cast<DbParameter>()
            .Select(parameter => new NativeParameterObservation(
                parameter.ParameterName,
                parameter.DbType,
                parameter is MySqlParameter native
                    ? native.MySqlDbType.ToString()
                    : parameter.DbType.ToString(),
                parameter.Size,
                parameter.Precision,
                parameter.Scale,
                true switch
                {
                    _ when parameter.Value is DBNull => null,
                    _ when parameter.Value is byte[] bytes => bytes.ToArray(),
                    _ => parameter.Value,
                }))
            .ToArray();

        lock (_nativeGate)
        {
            _nativeCommands.Add(
                new NativeCommandObservation(
                    kind,
                    command.CommandText,
                    parameters,
                    command.Transaction is not null,
                    NativeOpenReaders));
        }
    }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var node = modelBuilder.Entity<WriterReadNode>();
        node
            .ToTable("WriterNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        node
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        node
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        node
            .Property(row => row.Payload)
            .HasMaxLength(512);

        node.HasAlternateKey(row => new
        {
            row.GraphId,
            row.StorageId,
        });

        node
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        node.HasQueryFilter("SoftDelete", row => !row.Deleted);

        var named = modelBuilder.SharedTypeEntity<WriterReadNamedNode>(NamedNodeEntityName);
        named
            .ToTable("WriterNamedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        named
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        named
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        named
            .Property(row => row.Payload)
            .HasMaxLength(512);

        named
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        named.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        named.HasQueryFilter("SoftDelete", row => !row.Deleted);

        var rule = modelBuilder.Entity<WriterReadRule>();
        rule
            .ToTable("WriterRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        rule
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        rule
            .Property(row => row.Payload)
            .HasMaxLength(512);

        rule.HasIndex(row => new
        {
            row.GraphId,
            row.NodeStorageId,
        });

        rule
            .HasOne(row => row.Node)
            .WithMany(row => row.Rules)
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.NodeStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        rule.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        rule.HasQueryFilter("SoftDelete", row => !row.Deleted);

        var edge = modelBuilder.Entity<WriterReadEdge>();
        edge
            .ToTable("WriterEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        edge
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        edge
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        edge
            .Property(row => row.Payload)
            .HasMaxLength(512);

        edge
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        edge
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.FromStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.ToStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        edge.HasQueryFilter("SoftDelete", row => !row.Deleted);

        var sentinel = modelBuilder.Entity<WriterReadSentinel>();
        sentinel
            .ToTable("WriterSentinels")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        sentinel
            .Property(row => row.Id)
            .ValueGeneratedNever();

        sentinel
            .Property(row => row.Value)
            .HasMaxLength(256);

        // WHY: Only immutable topology changes the model. EF extracts TenantId from the executing context itself.
        if (FilterProfile is WriterReadFilterProfile.GlobalRules)
        {
            node.HasQueryFilter(
                "RuleEligibility",
                row => Rules.Any(ruleRow => ruleRow.GraphId == row.GraphId
                    && ruleRow.NodeStorageId == row.StorageId
                    && ruleRow.Enabled));
        }
        else if (FilterProfile is WriterReadFilterProfile.NavigationRules)
        {
            node.HasQueryFilter("RuleEligibility", row => row.Rules.Any(ruleRow => ruleRow.Enabled));
        }
    }
}

/// <summary>Separates immutable filter topologies while sharing each model across all runtime tenant values.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadBasisModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is WriterReadBasisContext writer
        ? (context.GetType(), writer.FilterProfile, designTime)
        : (context.GetType(), designTime);
}

/// <summary>A flat host node with payload and participation values deliberately outside covering indexes.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical principal identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical public identity within the graph scope.</summary>
    public Guid PublicId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the source-participation value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal named soft-delete filter value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets a visible optimistic value without automatic generation.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an unindexed, noncovered payload used by physical lock controls.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets the actual independently filtered dependent-rule navigation.</summary>
    public List<WriterReadRule> Rules { get; } = [];
}

/// <summary>A distinct CLR shape permits a real named shared root without introducing an EF hierarchy.</summary>
public sealed class WriterReadNamedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical identity.</summary>
    public long StorageId { get; init; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; init; }

    /// <summary>Gets or sets the canonical public identity.</summary>
    public Guid PublicId { get; init; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; init; }

    /// <summary>Gets or sets the source-participation value.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets or sets the normal soft-delete filter value.</summary>
    public bool Deleted { get; init; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; init; }

    /// <summary>Gets or sets an unindexed payload.</summary>
    public string Payload { get; init; } = string.Empty;
}

/// <summary>An independent filtered relation used to expose unchanged-node/mutated-dependency schedules.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadRule : INativeHostEntity
{
    /// <summary>Gets or sets the physical rule identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the physical node FK within that scope.</summary>
    public long NodeStorageId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets independently mutable eligibility.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal soft-delete value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an independently mutable unindexed payload.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual scoped physical principal navigation.</summary>
    public WriterReadNode Node { get; set; } = null!;
}

/// <summary>An actual host edge with canonical Guid identity and complete scoped long endpoint relationships.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical original identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical edge identity.</summary>
    public Guid PublicId { get; set; }

    /// <summary>Gets or sets the physical source FK.</summary>
    public long FromStorageId { get; set; }

    /// <summary>Gets or sets the physical target FK.</summary>
    public long ToStorageId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets source participation.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal soft-delete value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an unindexed payload.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual physical source navigation.</summary>
    public WriterReadNode Source { get; set; } = null!;

    /// <summary>Gets or sets the actual physical target navigation.</summary>
    public WriterReadNode Target { get; set; } = null!;
}

/// <summary>A Host-owned row whose committed presence/value exposes whole-transaction rollback.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadSentinel : INativeHostEntity
{
    /// <summary>Gets or sets the independently addressed sentinel or barrier identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the ordinary Host write used by transaction-outcome controls.</summary>
    public string Value { get; set; } = string.Empty;
}
