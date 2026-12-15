namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetReaderCleanupTests
{
    /// <summary>Requires host rollback and physical session disposal when actual temporary cleanup also
    /// fails.</summary>
    [Theory]
    [MemberData(nameof(WarningFailures))]
    public async Task SeedAsync_PostDmlWarningFailure_PreservesTheExistingAbortAndSessionDiscardBoundary(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = ReadFailure(schedule);
        var cleanup = new InvalidOperationException("Independent native warning reader cleanup failure.");
        var interceptor = new WorksetReaderFault("warnings", primary, cleanup, false);
        await using var context = database.CreateContext(interceptor: interceptor);
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;
        var originalThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        using var observation = database.Probe.Observe();
        interceptor.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(async () => await workset.SeedAsync(
            new NativeNodeKey(1, "a"),
            cancellationToken));

        var rowsBeforeCleanup = await ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{native.VisitedTable}}""",
            cancellationToken);

        interceptor.FailDrops = true;
        var disposal = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var reuse = await Record.ExceptionAsync(async () => await workset.SeedAsync(
            new NativeNodeKey(2, "b"),
            cancellationToken));

        await session.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        await transaction.DisposeAsync();
        await context.Database.CloseConnectionAsync();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var replacementThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        var gone = await Record.ExceptionAsync(async () => await ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{native.VisitedTable}}""",
            cancellationToken));

        // Assert
        AssertObservation(error, primary, cleanup, "warnings", schedule);
        Assert.Equal(1, rowsBeforeCleanup);
        Assert.True(interceptor.Reader!.InnerDisposed);
        Assert.True(native.RequiresHostAbort);
        Assert.True(native.RequiresSessionDiscard);
        var failures = Assert
            .IsType<AggregateException>(disposal)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(failures, failure => ReferenceEquals(failure, interceptor.DropFailure));
        Assert.Contains(
            failures,
            failure => failure is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                }
                && failure.Data["RequiresHostAbort"] is true
                && failure.Data["RequiresSessionDiscard"] is true);

        Assert.IsType<ObjectDisposedException>(reuse);
        Assert.NotEqual(originalThread, replacementThread);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(gone)
                .Number);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
