namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Proves MariaDB error 1020 or MySQL error 1213 destroys the complete Host unit and its
    /// savepoint.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadNativeNodeAsync_Snapshot_ConflictRollsBackTheHostSentinelAndCannotBeRecoveredBySavepoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.On, cancellationToken);
        if (!fixture.Database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Value, "host-before-savepoint"),
                cancellationToken);

        await transaction.CreateSavepointAsync("graph_protection", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        await using var writer = fixture.CreateContext();
        var changed = await writer
            .Nodes
            .Where(row => row.StorageId == 101)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Payload, "after")
                    .SetProperty(row => row.Version, 2L),
                cancellationToken);

        WriterReadRow? observed = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var primary = fixture.Database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () => observed = await WriterReadBasisFixture.ReadNativeNodeAsync(
                host,
                7,
                WriterReadBasisFixture.PrimaryNodeId,
                WriterReadLock.Share,
                cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                host,
                writer,
                async (sql, callbackCancellationToken) =>
                {
                    await using var command = host
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    command.Transaction = transaction.GetDbTransaction();
                    command.CommandText = sql;
                    host.RecordNative(command, "nonquery");
                    await command.ExecuteNonQueryAsync(callbackCancellationToken);
                },
                cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var committedSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var savepointCleanup = await Record.ExceptionAsync(()
            => transaction.RollbackToSavepointAsync("graph_protection", cancellationToken));

        var afterSavepointAttempt = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var hostCleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));
        WriteEvidence(
            "snapshot full-abort",
            target,
            before,
            after,
            null,
            fixture,
            host,
            writer);

        WriteError("originating", primary);
        WriteError("savepoint-cleanup", savepointCleanup);
        WriteError("host-cleanup", hostCleanup);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(
            "before",
            Assert.IsType<WriterReadRow>(old)
                .Payload);

        Assert.Null(observed);
        var conflict = Assert.IsType<MySqlException>(primary);
        Assert.Equal(
            fixture.Database.Target.IsMariaDb
                ? 1020
                : 1213,
            conflict.Number);

        Assert.Equal(
            fixture.Database.Target.IsMariaDb
                ? "HY000"
                : "40001",
            conflict.SqlState);

        Assert.False(after.InTransaction);
        Assert.False(afterSavepointAttempt.InTransaction);
        Assert.Equal("committed-before", committedSentinel);
        var lostSavepoint = Assert.IsType<MySqlException>(savepointCleanup);
        Assert.Equal(1305, lostSavepoint.Number);
        Assert.Equal("42000", lostSavepoint.SqlState);
        Assert.Null(hostCleanup);
        Assert.Same(before.NativeTransaction, after.NativeTransaction);
        Assert.Equal(before.TransactionId, after.TransactionId);
        Assert.Equal(before.ConnectionId, after.ConnectionId);
        AssertReadersClosed(fixture, host, writer);
    }
}
