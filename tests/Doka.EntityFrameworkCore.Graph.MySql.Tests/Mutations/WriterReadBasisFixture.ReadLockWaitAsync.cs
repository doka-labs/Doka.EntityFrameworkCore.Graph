namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed partial class WriterReadBasisFixture
{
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
}
