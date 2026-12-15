namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CancelAsync_CanceledExecution_StillDropsOwnedTemporaryRolesWithoutCancelingRequiredCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLongNodesAsync(database, [11], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            canceled.Token);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, canceled.Token);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            canceled.Token);

        var table = ((MySqlGraphWorkset<long>)workset).VisitedTable;
        await workset.SeedAsync(11, canceled.Token);
        using var observation = database.Probe.Observe();

        // Act
        await canceled.CancelAsync();
        var error = await Record.ExceptionAsync(async () => await workset.ReadCurrentAsync(1, canceled.Token));
        await workset.DisposeAsync();
        var gone = await Record.ExceptionAsync(async () => await ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{table}}""",
            cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(gone)
                .Number);

        Assert.Equal(
            3,
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE ",
                StringComparison.Ordinal)));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }
}
