namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ANativeSnapshot1020Abort_IsDistinctFromTheSubsequentMissingMarkerCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        if (database.Target.IsMariaDb)
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION innodb_snapshot_isolation = ON", cancellationToken);
        }
        else
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        var before = await ScalarAsync(
            context,
            "SELECT `Value` FROM `MutationOriginal` WHERE `Id`=1",
            cancellationToken);

        await using var writer = database.CreateContext();
        var affected = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `MutationOriginal` SET `Value`=2 WHERE `Id`=1",
            cancellationToken);

        // Act
        var primary = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () =>
            {
                await using var reader = await MySqlGraphCommand.ReadAsync(
                    scope.Lease,
                    execution,
                    "SELECT `Id`,`Value` FROM `MutationOriginal` WHERE `Id`=1 FOR UPDATE",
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
                        scope.Lease,
                        execution,
                        sql,
                        null,
                        callbackCancellationToken);
                },
                cancellationToken);

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before await using var observer = database.CreateContext();
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var observer = database.CreateContext();
        var committed = await ReadRelationAsync(observer, cancellationToken);
        var finalValue = await ScalarAsync(
            observer,
            "SELECT `Value` FROM `MutationOriginal` WHERE `Id`=1",
            cancellationToken);

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(1, affected);
        var abort = Assert.IsType<MySqlException>(primary);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            abort.Number);

        Assert.Equal(
            database.Target.IsMariaDb
                ? "HY000"
                : "40001",
            abort.SqlState);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.False(facts.MarkerRolledBack);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number),
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number));

        Assert.Equal((1L, 1L, 1L), committed);
        Assert.Equal(2, finalValue);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
