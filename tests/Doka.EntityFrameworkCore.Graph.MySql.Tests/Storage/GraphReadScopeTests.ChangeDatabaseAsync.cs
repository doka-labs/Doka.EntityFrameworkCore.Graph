namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ChangeDatabaseAsync_ChangingDatabaseOnTheSamePhysicalSession_InvalidatesTheHeldGraphReadView(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var secondDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(firstDatabase, cancellationToken);
        await GraphDirectReadTests.SeedLiteralAsync(secondDatabase, cancellationToken);
        int otherEdges;

        await using (var other = secondDatabase.CreateContext())
        {
            await other
                .Set<NativeEdge>()
                .ExecuteDeleteAsync(cancellationToken);

            otherEdges = await other
                .Set<NativeEdge>()
                .CountAsync(cancellationToken);
        }

        await using var context = firstDatabase.CreateContext();
        var originalEdges = await context
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var source = new MySqlGraphReadSource<long, long, SimpleEdgeKey<long>>(request);
        var originalNode = await source.InspectNodeAsync(1, execution, cancellationToken);
        var held = source.GetInitializedSession(execution, cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        var originalThread = connection.ServerThread;
        using var observation = firstDatabase.Probe.Observe();

        // Act
        await connection.ChangeDatabaseAsync(secondDatabase.Name, cancellationToken);
        var changedDatabase = connection.Database;
        var changedThread = connection.ServerThread;
        var error = Record.Exception(() => held.Validate(cancellationToken));
        var commandsBeforeCleanup = firstDatabase.Probe.Commands;
        var cleanupError = await Record.ExceptionAsync(async () => await source.DisposeAsync());
        var preservedTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        var stateAfterCleanup = connection.State;
        _output.WriteLine(
            "Changed native database="
            + changedDatabase
            + "; thread unchanged="
            + (originalThread == changedThread)
            + "; host transaction preserved="
            + preservedTransaction);

        _output.WriteLine(error?.ToString() ?? "The changed database was not rejected.");

        // Assert
        Assert.True(originalNode.Exists);
        Assert.True(originalEdges > 0);
        Assert.Equal(0, otherEdges);
        Assert.Equal(secondDatabase.Name, changedDatabase);
        Assert.Equal(originalThread, changedThread);
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(commandsBeforeCleanup);
        Assert.Null(cleanupError);
        Assert.True(preservedTransaction);
        Assert.Equal(ConnectionState.Open, stateAfterCleanup);
        Assert.Equal(0, firstDatabase.Probe.OpenReaders);
    }
}
