namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    [Theory]
    [MemberData(nameof(ResetModes))]
    public async Task CreateContext_SuccessfulCleanup_LeavesNoTemporaryRolesWhenTheSameNativePoolSessionIsRentedAgain(
        string target,
        bool reset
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

        string table;
        int originalThread;

        // Act
        await using (var first = database.CreateContext(pooling: true, reset: reset))
        {
            await using var transaction = await first.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var binding = first
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding;

            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
            var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
                session,
                GraphInstanceKey.Of(7L),
                cancellationToken);

            table = ((MySqlGraphWorkset<long>)workset).VisitedTable;
            originalThread = ((MySqlConnection)first.Database.GetDbConnection()).ServerThread;
            await workset.SeedAsync(11, cancellationToken);
            await workset.DisposeAsync();
        }

        await using var second = database.CreateContext(pooling: true, reset: reset);
        await second.Database.OpenConnectionAsync(cancellationToken);
        var rerentedThread = ((MySqlConnection)second.Database.GetDbConnection()).ServerThread;

        var error = await Record.ExceptionAsync(async () => await ScalarAsync(
            second,
            $$"""SELECT COUNT(*) FROM {{table}}""",
            cancellationToken));

        await second.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(originalThread, rerentedThread);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
