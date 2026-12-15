namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_RejectedReaderCreation_ReleasesOnlyItsExtraEFOpenReference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new CreationReenteringHostFault { Trigger = "SELECT 7 AS `OuterEpochReader`" };
        var created = CreateLoggedContext(database, true, false, interceptor);
        await using var provider = created.Provider;
        await using var context = created.Context;
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var native = context.Database.GetDbConnection();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphCommand.ReadAsync(
                frame.Lease,
                execution,
                interceptor.Trigger,
                null,
                cancellationToken);
        });

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("Reader creation unexpectedly succeeded."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before var hostStillOwned = native.State; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var hostStillOwned = native.State;
        var hostTransactionStillActive = facts.FinalTransactionActive;
        await host.RollbackAsync(cancellationToken);
        var afterHostAbort = native.State;

        // WHY: Preserve the old leak's state before test cleanup, then release that single leaked
        // reference so its negative probe does not leave the shared fixture connection open.
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.IsType<GraphQueryException>(error);
        Assert.Equal(ConnectionState.Open, hostStillOwned);
        Assert.True(hostTransactionStillActive);
        Assert.Equal(ConnectionState.Closed, afterHostAbort);
        Assert.Same(error, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AnActualNativeAbort_RetiresTheEpochFromFreshActivityNotItsErrorNumber(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        if (database.Target.IsMariaDb)
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION innodb_snapshot_isolation = ON", cancellationToken);
        }
        else
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`,`Payload`)
            VALUES (1,7,1,0,1,'before')
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        string? before = null;

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            "SELECT `Payload` FROM `NativeNodes` WHERE `StorageId`=1",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                before = reader.DbDataReader.GetString(0);
            }
        }

        await using var writer = database.CreateContext();
        var affected = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload`='after' WHERE `StorageId`=1",
            cancellationToken);

        // Act
        var error = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () =>
            {
                await using var reader = await MySqlGraphCommand.ReadAsync(
                    frame.Lease,
                    execution,
                    "SELECT `Payload` FROM `NativeNodes` WHERE `StorageId`=1 FOR UPDATE",
                    null,
                    cancellationToken);

                await reader.DbDataReader.ReadAsync(cancellationToken);
            })
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                writer,
                async (sql, callbackCancellationToken) =>
                {
                    _ = await MySqlGraphCommand.ExecuteAsync(
                        frame.Lease,
                        execution,
                        sql,
                        null,
                        callbackCancellationToken);
                },
                cancellationToken);

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The expected native abort did not occur."),
            CancellationToken.None);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (var retiredAfterFreshProbe = authority.IsRetired;); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retiredAfterFreshProbe = authority.IsRetired;

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await
        // context.Database.CloseConnectionAsync();); this native identity transition is part of the assertion, while
        // using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal("before", before);
        Assert.Equal(1, affected);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.True(retiredAfterFreshProbe);
        Assert.Same(error, facts.PrimaryFailure);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.False(facts.MarkerRolledBack);
        Assert.Collection(
            facts.CleanupFailures,
            cleanup => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanup)
                    .Number),
            cleanup => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanup)
                    .Number));

        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(error));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
