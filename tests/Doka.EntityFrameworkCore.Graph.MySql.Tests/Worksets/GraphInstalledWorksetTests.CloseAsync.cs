namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphInstalledWorksetTests
{
    [Theory]
    [MemberData(nameof(AbortModes))]
    public async Task CloseAsync_HostRollbackAndPhysicalDisconnect_LeaveNoCommittedInstalledOperationOrphans(
        string target,
        bool disconnect
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        await workset.SeedAsync(new NativeNodeKey(2, "a"), cancellationToken);
        var rowsBefore = await TotalRowsAsync(context, cancellationToken);
        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var externallyVisible = await TotalRowsAsync(observer, cancellationToken);

        // Act
        if (disconnect)
        {
            await context
                .Database
                .GetDbConnection()
                .CloseAsync();
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        var cleanupError = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var sessionError = await Record.ExceptionAsync(async () => await session.DisposeAsync());
        await transaction.DisposeAsync();
        var rowsAfter = await TotalRowsAsync(observer, cancellationToken);
        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;

        // Assert
        Assert.Equal(3, rowsBefore);
        Assert.Equal(0, externallyVisible);
        Assert.Equal(0, rowsAfter);
        Assert.IsType<AggregateException>(cleanupError);
        Assert.True(native.RequiresHostAbort);
        Assert.Equal(disconnect, native.RequiresSessionDiscard);
        if (disconnect)
        {
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(sessionError)
                    .Reason);
        }
        else
        {
            Assert.Null(sessionError);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }
}
