namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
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

                object[] parameters =
                [
                    entity.FindProperty(payload)!
                        .GetRelationalTypeMapping()
                        .CreateParameter(parameterCommand, "payload", "competitor-after-host", false),
                    entity.FindProperty("StorageId")!
                        .GetRelationalTypeMapping()
                        .CreateParameter(parameterCommand, "storage", storage, false),
                ];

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
}
