namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes the actual selected engine without assuming MariaDB-only session variables.</summary>
internal static class MySqlTestSessionFacts
{
    /// <summary>Checks the native temporary DDL independently of SHOW COLUMNS' Extra rendering.</summary>
    internal static async Task RequireInertTemporaryDeclarationAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""SHOW CREATE TABLE `{{table.Replace("`", "``", StringComparison.Ordinal)}}`""";
        await using var reader = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.Equal(2, reader.FieldCount);
        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.Equal(table, reader.GetString(0));
        var declaration = reader.GetString(1);

        Assert.StartsWith("CREATE TEMPORARY TABLE ", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AUTO_INCREMENT", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("GENERATED ALWAYS", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" ON UPDATE ", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CURRENT_TIMESTAMP", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.False(await reader.ReadAsync(cancellationToken));
        Assert.False(await reader.NextResultAsync(cancellationToken));
    }

    /// <summary>Records original native header and NULL/value evidence without interpreting text as SQL NULL.</summary>
    internal static object DescribeCell(
        MySqlDataReader reader,
        int ordinal
    )
    {
        var value = reader.GetValue(ordinal);
        var text = value as string;

        return new
        {
            ordinal,
            name = reader.GetName(ordinal),
            providerType = reader.GetDataTypeName(ordinal),
            fieldType = reader.GetFieldType(ordinal)
                .FullName,
            isDBNull = reader.IsDBNull(ordinal),
            valueType = value.GetType()
                .FullName,
            text,
            utf8Hex = text is null
                ? null
                : Convert.ToHexString(Encoding.UTF8.GetBytes(text)),
            readerType = reader.GetType()
                .FullName,
        };
    }

    /// <summary>Serializes diagnostic reads and the native cache's required quiet interval per owned server.</summary>
    internal static async Task<T> ReadLockObservationAsync<T>(
        SemaphoreSlim gate,
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken
    )
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            // WHY: INNODB_TRX snapshots need more than 100ms without another diagnostic read to refresh.
            // Own the quiet interval and read together so concurrent observers cannot keep stale snapshots alive.
            await Task.Delay(TimeSpan.FromMilliseconds(125), cancellationToken);

            return await read(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Reports whether the given server thread currently waits for an InnoDB lock.</summary>
    internal static async Task<bool> ReadLockWaitingAsync(
        DbContext observer,
        SemaphoreSlim gate,
        int thread,
        CancellationToken cancellationToken
    )
    {
        await using var command = observer
            .Database
            .GetDbConnection()
            .CreateCommand();

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@thread";
        parameter.Value = thread;
        command.Parameters.Add(parameter);

        if (!IsMariaDb(observer))
        {
            // WHY: Measured on MySQL 9.7.4: every INNODB_TRX read fails with error 3854 while any other session waits
            // on a statement whose text is not valid UTF-8, such as an inline binary parameter; MySQL 8.4.13 and
            // MariaDB read it. The live performance_schema wait rows carry no statement text on every MySQL.
            command.CommandText = """
            SELECT 1 FROM performance_schema.data_lock_waits AS w
            JOIN performance_schema.threads AS t ON t.THREAD_ID = w.REQUESTING_THREAD_ID
            WHERE t.PROCESSLIST_ID = @thread LIMIT 1
            """;

            return await command.ExecuteScalarAsync(cancellationToken) is not null and not DBNull;
        }

        command.CommandText = """
        SELECT 1 FROM information_schema.INNODB_TRX
        WHERE trx_mysql_thread_id = @thread AND trx_state = 'LOCK WAIT'
        """;

        // WHY: ReadLockObservationAsync awaits this command read before the command owner can be disposed.
        // ReSharper disable once AccessToDisposedClosure
        Func<CancellationToken, Task<object?>> read = command.ExecuteScalarAsync;

        return await ReadLockObservationAsync(gate, read, cancellationToken) is not null and not DBNull;
    }

    /// <summary>Reads the connected server handshake family, rather than inferring it from a version number.</summary>
    internal static bool IsMariaDb(
        DbContext context
    ) => context
        .Database
        .GetDbConnection()
        .ServerVersion
        .Contains("MariaDB", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the engine's native variable projection without visiting an InnoDB data table.</summary>
    internal static string SessionSql(
        DbContext context
    ) => IsMariaDb(context)
        ? """
        SELECT VERSION(), @@session.tx_isolation, @@session.autocommit, @@session.innodb_snapshot_isolation,
        @@session.optimizer_switch, @@in_transaction, CONNECTION_ID()
        """

        // WHY: MySQL has current locking reads without MariaDB's strict-snapshot option. Its false value
        // here describes that effective profile; the retained VERSION identifies the absent option.
        : """
        SELECT VERSION(), @@session.transaction_isolation, @@session.autocommit, FALSE,
        @@session.optimizer_switch, FALSE, CONNECTION_ID()
        """;

    /// <summary>Applies a real MariaDB profile or proves MySQL rejects that exact extension request.</summary>
    internal static async Task ApplySnapshotProfileAsync(
        DbContext context,
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = enabled
            ? "SET SESSION innodb_snapshot_isolation = 1"
            : "SET SESSION innodb_snapshot_isolation = 0";

        if (IsMariaDb(context))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);

            return;
        }

        // WHY: The extension's absence is an asserted native negative control. Each caller then
        // exercises the ordinary MySQL locking/protection route instead of pretending to enable it.
        var unsupported =
            await Record.ExceptionAsync(async () => await command.ExecuteNonQueryAsync(cancellationToken));

        Assert.Equal(
            1193,
            Assert.IsType<MySqlException>(unsupported)
                .Number);
    }

    /// <summary>Reads the actual extension flag, returning null when this engine exposes no such variable.</summary>
    internal static async Task<bool?> ReadSnapshotProfileAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SHOW SESSION VARIABLES LIKE 'innodb_snapshot_isolation'";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var value = reader
                .GetString(1)
                .ToUpperInvariant() switch
            {
                "ON" or "1" => true,
                "OFF" or "0" => false,
                _ => throw new InvalidOperationException("The observed native snapshot flag has an unknown value."),
            };

        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The actual native snapshot variable is not unique.");
        }

        return value;
    }

    /// <summary>Proves transaction activity using an owned native marker when no system variable exists.</summary>
    internal static Task<bool> ReadTransactionActiveAsync(
        DbContext context,
        CancellationToken cancellationToken,
        Action<DbCommand, string>? observe = null
    ) => ReadTransactionActiveAsync(
        context.Database.GetDbConnection(),
        context.Database.CurrentTransaction?.GetDbTransaction(),
        cancellationToken,
        observe);

    /// <summary>Uses the same native witness for fixtures borrowing an already open raw connection.</summary>
    internal static async Task<bool> ReadTransactionActiveAsync(
        DbConnection connection,
        DbTransaction? transaction,
        CancellationToken cancellationToken,
        Action<DbCommand, string>? observe = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;

        if (connection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase))
        {
            command.CommandText = "SELECT @@in_transaction";
            observe?.Invoke(command, "scalar");

            return Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        // WHY: SAVEPOINT does not start an InnoDB consistent read. Outside a transaction MySQL
        // forgets it immediately; successful release proves this actual session retained the marker.
        var marker = "graph_test_activity_"
            + Guid
                .NewGuid()
                .ToString("N");

        command.CommandText = $$"""SAVEPOINT `{{marker}}`""";
        observe?.Invoke(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = $$"""RELEASE SAVEPOINT `{{marker}}`""";
        observe?.Invoke(command, "nonquery");

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }
        catch (MySqlException failure) when (failure.Number == 1305)
        {
            return false;
        }
    }
}
