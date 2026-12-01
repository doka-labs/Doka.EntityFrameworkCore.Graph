namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_ACompatibleNativeTransactionWrapper_ChangeStillInvalidatesTheStrictReadAdapter(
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

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var original = await context.Database.UseTransactionAsync(native, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var read = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Ending original precedes the next host-wrapper/context/visibility action (await using var replacement
        // = await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition
        // is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await original!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var error = Record.Exception(read.Validate);

        // WHY: This explicit read.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var cleanupError = await Record.ExceptionAsync(async () => await read.DisposeAsync());
        var fresh = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        fresh.Validate();
        await fresh.DisposeAsync();
        var answer = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.NotSame(original, replacement);
        Assert.Same(original, read.Transaction);
        Assert.Same(native, replacement!.GetDbTransaction());
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Null(cleanupError);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
