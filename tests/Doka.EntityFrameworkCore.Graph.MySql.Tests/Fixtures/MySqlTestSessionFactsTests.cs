namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the native lock-wait observer that the lock fixtures share.</summary>
public sealed class MySqlTestSessionFactsTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the selected engine's shared server with a separately owned database.</summary>
    /// <param name="fixture">The existing owner of isolated native databases.</param>
    public MySqlTestSessionFactsTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Detects a waiter whose statement text carries a byte that is not valid UTF-8, and does not report the idle
    /// holder of the lock as waiting.
    /// </summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadLockWaitingAsync_WaiterWithNonUtf8StatementText_IsDetectedBesideTheIdleHolder(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var setup = database.CreateContext();
        await setup.Database.ExecuteSqlRawAsync(
            "CREATE TABLE `LockWaitRows` (`Key` VARBINARY(4) NOT NULL PRIMARY KEY, `Value` INT NOT NULL)",
            cancellationToken);

        await setup.Database.ExecuteSqlRawAsync(
            "INSERT INTO `LockWaitRows` (`Key`, `Value`) VALUES (0xD1, 1)",
            cancellationToken);

        await using var holder = database.CreateContext();
        await using var holding = await holder.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await holder.Database.ExecuteSqlRawAsync(
            "UPDATE `LockWaitRows` SET `Value` = 2 WHERE `Key` = 0xD1",
            cancellationToken);

        var holderThread = Assert.IsType<MySqlConnection>(holder.Database.GetDbConnection())
            .ServerThread;

        await using var waiter = database.CreateContext();
        await using var waiting = await waiter.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var waiterConnection = Assert.IsType<MySqlConnection>(waiter.Database.GetDbConnection());
        var waiterThread = waiterConnection.ServerThread;
        await using var read = waiterConnection.CreateCommand();
        read.Transaction = Assert.IsType<MySqlTransaction>(waiting.GetDbTransaction());
        read.CommandText = "SELECT `Value` FROM `LockWaitRows` WHERE `Key` = @key LOCK IN SHARE MODE";
        read.Parameters.AddWithValue("@key", new byte[] { 0xD1 });

        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var gate = database.NativeLockObservationGate;
        var detected = false;

        // Act
        var blocked = read.ExecuteScalarAsync(cancellationToken);

        while (!blocked.IsCompleted
            && !detected)
        {
            detected = await MySqlTestSessionFacts.ReadLockWaitingAsync(
                observer,
                gate,
                waiterThread,
                cancellationToken);
        }

        var holderWaiting = await MySqlTestSessionFacts.ReadLockWaitingAsync(
            observer,
            gate,
            holderThread,
            cancellationToken);

        await holding.RollbackAsync(CancellationToken.None);
        var released = await blocked;

        // Assert
        Assert.True(detected);
        Assert.False(holderWaiting);
        Assert.Equal(1, Convert.ToInt32(released, CultureInfo.InvariantCulture));
    }
}
