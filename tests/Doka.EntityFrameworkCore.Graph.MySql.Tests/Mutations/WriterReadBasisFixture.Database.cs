namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed partial class WriterReadBasisFixture
{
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
        WriterReadFilterProfile filters = WriterReadFilterProfile.Flat,
        IModel? model = null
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

        if (model is not null)
        {
            builder.UseModel(model);
        }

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
}
