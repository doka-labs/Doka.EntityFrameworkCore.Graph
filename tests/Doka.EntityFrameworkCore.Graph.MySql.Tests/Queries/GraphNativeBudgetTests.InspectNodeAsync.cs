namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectNodeAsync_NativeIo_ConsumesTheExistingElapsedScopeAndCleansTheBorrowedHostView(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        var clock = new ManualExecutionClock();
        var interceptor = new AdvanceAfterNativeRead(clock);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 1000,
            },
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        var source = new MySqlGraphReadSource<long, long, SimpleEdgeKey<long>>(request);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await source.InspectNodeAsync(1, execution, cancellationToken));

        await source.DisposeAsync();

        // Assert
        Assert.True(interceptor.Advanced);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "SELECT VERSION()",
                    StringComparison.Ordinal)
                && command.HasTransaction);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }
}
