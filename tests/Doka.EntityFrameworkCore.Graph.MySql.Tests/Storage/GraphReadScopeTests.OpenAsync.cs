namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task OpenAsync_HeldLogicalSession_RejectsContextOrSharedConnectionOverlapBeforeNativeIo(
        string target,
        bool sharedConnection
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
        await using var first = database.CreateContext();
        await using var other = database.CreateContext();
        await using var transaction = await first.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var firstBinding = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var held = await MySqlGraphSession.OpenAsync(firstBinding, execution, true, cancellationToken);
        var rejectedContext = sharedConnection
            ? other
            : first;

        IDbContextTransaction? sharedTransaction = null;

        if (sharedConnection)
        {
            other.Database.SetDbConnection(first.Database.GetDbConnection(), contextOwnsConnection: false);
            sharedTransaction = await other.Database.UseTransactionAsync(
                transaction.GetDbTransaction(),
                cancellationToken);
        }

        await using var sharedTransactionCleanup = sharedTransaction;
        var rejectedBinding = rejectedContext
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphReadScope.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken));

        var rejectedCommands = database.Probe.Commands;
        var originalLeaseError = Record.Exception(() => held.Validate(cancellationToken));
        var secondError = await Record.ExceptionAsync(async () =>
            await MySqlGraphReadScope.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken));

        var repeatedCommands = database.Probe.Commands;
        await held.DisposeAsync();
        var fresh = await MySqlGraphSession.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken);
        var freshLeaseError = Record.Exception(() => fresh.Validate(cancellationToken));
        await fresh.DisposeAsync();
        var freshAnswer = await rejectedContext
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ContainsNodeAsync(1, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(secondError)
                .Reason);

        Assert.Empty(rejectedCommands);
        Assert.Empty(repeatedCommands);
        Assert.Null(originalLeaseError);
        Assert.Null(freshLeaseError);
        Assert.True(freshAnswer);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT VERSION()",
                StringComparison.Ordinal));

        Assert.Same(first.Database.GetDbConnection(), rejectedContext.Database.GetDbConnection());
        Assert.Equal(sharedConnection, !ReferenceEquals(first, rejectedContext));
        Assert.Same(transaction, first.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            first.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
