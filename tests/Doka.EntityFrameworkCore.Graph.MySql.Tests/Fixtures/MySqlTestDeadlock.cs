namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Creates a genuine native transaction abort without MariaDB's strict-snapshot extension.</summary>
internal static class MySqlTestDeadlock
{
    /// <summary>Installs isolated physical conflict rows before the Host begins its transaction.</summary>
    internal static async Task CreateRowsAsync(
        DbContext context,
        CancellationToken token
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TABLE `GraphTestDeadlockRows` (`Id` int PRIMARY KEY, `Value` int NOT NULL) ENGINE=InnoDB",
            token);

        // WHY: A legal full scan of the competitor's ballast must never visit the host-held conflict record.
        // Separate tables make that isolation independent of optimizer estimates and access-path selection.
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TABLE `GraphTestDeadlockWeightRows` (`Id` int PRIMARY KEY, `Value` int NOT NULL) ENGINE=InnoDB",
            token);

        await context.Database.OpenConnectionAsync(token);

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = "INSERT INTO `GraphTestDeadlockRows` (`Id`,`Value`) VALUES (1,0); "
                + "INSERT INTO `GraphTestDeadlockWeightRows` (`Id`,`Value`) VALUES "
                + string.Join(
                    ',',
                    Enumerable
                        .Range(2, 256)
                        .Select(value => "("
                            + value.ToString(CultureInfo.InvariantCulture)
                            + ",0)"));

            await command.ExecuteNonQueryAsync(token);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Closes a real two-session lock cycle and returns the actual smaller Host victim's exception.</summary>
    internal static Task<Exception?> AbortHostAsync(
        DbContext host,
        DbContext writer,
        Func<string, CancellationToken, Task> dispatchHost,
        CancellationToken token
    ) =>
        AbortHostCoreAsync(
            host,
            writer,
            null,
            current => dispatchHost(
                "UPDATE `GraphTestDeadlockWeightRows` SET `Value`=3 WHERE `Id`=2",
                current),
            token);

    /// <summary>Aborts the genuine Graph/EF terminal while its required native record closes the lock cycle.</summary>
    internal static Task<Exception?> AbortHostAsync(
        DbContext host,
        DbContext writer,
        string competingRecord,
        Func<CancellationToken, Task> dispatchHost,
        CancellationToken token
    ) =>
        AbortHostCoreAsync(host, writer, competingRecord, dispatchHost, token);

    private static async Task<Exception?> AbortHostCoreAsync(
        DbContext host,
        DbContext writer,
        string? competingRecord,
        Func<CancellationToken, Task> dispatchHost,
        CancellationToken token
    )
    {
        await using var competing = await writer.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var hostAffected = await host.Database.ExecuteSqlRawAsync(
            "UPDATE `GraphTestDeadlockRows` SET `Value`=1 WHERE `Id`=1",
            token);

        var competingAffected = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `GraphTestDeadlockWeightRows` SET `Value`=2",
            token);

        Assert.Equal(1, hostAffected);
        Assert.Equal(256, competingAffected);

        if (competingRecord is not null)
        {
            // WHY: The real terminal must encounter this writer-owned record itself. Injecting a
            // different failing SQL command would not prove the Graph/EF child's native abort boundary.
            await using var command = writer
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = competing.GetDbTransaction();
            command.CommandText = competingRecord;
            await using var reader = await command.ExecuteReaderAsync(token);
            Assert.True(await reader.ReadAsync(token));
            Assert.False(await reader.ReadAsync(token));
        }

        // WHY: InnoDB chooses the smaller transaction as victim. The competitor changes 256 rows;
        // the Host changes only its existing sentinel and one isolated row before closing the cycle.
        var blockedWriter = writer.Database.ExecuteSqlRawAsync(
            "UPDATE `GraphTestDeadlockRows` SET `Value`=2 WHERE `Id`=1",
            token);

        var error = await Record.ExceptionAsync(() => dispatchHost(token));

        if (error?.GetBaseException() is not MySqlException { Number: 1213 })
        {
            // WHY: A rejected Host dispatch may never close the lock cycle. Release its held row
            // before draining the competitor so the actual failure cannot strand fixture cleanup.
            await host.Database.RollbackTransactionAsync(CancellationToken.None);
        }

        var writerAffected = await blockedWriter;
        await competing.CommitAsync(token);
        Assert.Equal(1, writerAffected);
        Assert.Equal(
            1213,
            Assert.IsType<MySqlException>(error?.GetBaseException())
                .Number);

        return error;
    }
}
