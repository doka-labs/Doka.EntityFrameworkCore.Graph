namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ConsumerPauseCountsInTheSameElapsedScopeWhileAClosedReaderBatch_IsRetained(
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
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var clock = new ManualExecutionClock();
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
        var node = await source.InspectNodeAsync(1, execution, cancellationToken);
        var destination = await source.InspectNodeAsync(4, execution, cancellationToken);
        var cursor = await source.OpenEdgesAsync(
            node.CanonicalKey,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var batch = await cursor.ReadAsync(cancellationToken);
        var firstCount = batch?.Count ?? 0;
        var retainedAtPause = execution.RetainedRecords;
        var readersAtPause = database.Probe.OpenReaders;
        var commandsBeforePause = database.Probe.Commands.Count;
        clock.Advance(TimeSpan.FromTicks(11));
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        var commandsAfterResume = database.Probe.Commands.Count;
        batch?.Dispose();
        await cursor.DisposeAsync();
        await source.DisposeAsync();

        // Assert
        Assert.True(node.Exists);
        Assert.True(destination.Exists);
        Assert.Equal(2, firstCount);
        Assert.True(retainedAtPause > 0);
        Assert.Equal(0, readersAtPause);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(commandsBeforePause, commandsAfterResume);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }
}
