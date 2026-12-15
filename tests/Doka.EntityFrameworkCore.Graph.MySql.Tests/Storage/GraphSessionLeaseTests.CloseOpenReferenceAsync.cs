namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CloseOpenReferenceAsync_ClosingThe_OpenReferenceKeepsTheGatesUntilTheOwnerIsDisposed(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var held = await MySqlGraphSessionLease.OpenAsync(
            rental,
            execution,
            transaction,
            cancellationToken);

        var originalThread = held.NativeConnection.ServerThread;

        // Act
        await held.CloseOpenReferenceAsync();
        await held.CloseOpenReferenceAsync();
        var blocked = await Record.ExceptionAsync(async ()
            => await MySqlGraphSessionLease.OpenAsync(rental, execution, transaction, cancellationToken));

        var afterReferenceClose = context.Database.GetDbConnection()
            .State;

        // WHY: Held and held is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        await held.DisposeAsync();

        // WHY: The test releases the held lease at the selected transition; final cleanup then checks idempotence.
        // ReSharper disable once DisposeOnUsingVariable
        await held.DisposeAsync();
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            rental,
            execution,
            transaction,
            cancellationToken);

        var freshThread = fresh.NativeConnection.ServerThread;

        // WHY: The explicit release of fresh creates the expired/released-owner state tested by the following
        // operation (await context.Database.CloseConnectionAsync();); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();
        await context.Database.CloseConnectionAsync();
        var afterHostOpenClose = context.Database.GetDbConnection()
            .State;

        // WHY: Ending transaction precedes the next host-wrapper/context/visibility action (Assert.Equal(); this
        // native identity transition is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(blocked)
                .Reason);

        Assert.Equal(ConnectionState.Open, afterReferenceClose);
        Assert.Equal(originalThread, freshThread);

        // WHY: Explicit host-open and transaction references outlive the one graph reference.
        Assert.Equal(ConnectionState.Open, afterHostOpenClose);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(OverlapCases))]
    public async Task CloseOpenReferenceAsync_AnIncompleteExplicit_CloseRejectsAnotherCloseOrDisposalWithoutUnlocking(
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

        var barrier = new CloseBarrier();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var other = database.CreateContext();
        other.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        var rejectedRental = GraphContextRental.Capture(
            sharedConnection
                ? other
                : context,
            sharedConnection
                ? other.Model
                : context.Model);

        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);
        MySqlGraphSessionLease? unexpected = null;
        Exception? overlap = null;
        var disposalWasImmediate = false;
        var closeWasImmediate = false;

        // Act
        var closing = lease.CloseOpenReferenceAsync();

        Task<Exception?>? disposing = null;
        Task<Exception?>? repeatedClose = null;
        Exception? failure = null;

        try
        {
            var reached = await Task
                .WhenAny(closing, barrier.Reached)
                .WaitAsync(cancellationToken);

            if (!ReferenceEquals(reached, barrier.Reached))
            {
                await closing;
                throw new InvalidOperationException("The real native close did not reach its interceptor boundary.");
            }

            // WHY: xUnit returns ValueTask; retain one Task for completion inspection and later draining.
            disposing = Record

                // WHY: The close barrier is released and both probe tasks are drained before the captured lease leaves
                // scope.
                // WHY: The Act phase deliberately closes lease before .AsTask(); and the subsequent
                // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
                // phase throws.
                // ReSharper disable once AccessToDisposedClosure
                // ReSharper disable once DisposeOnUsingVariable
                .ExceptionAsync(async () => await lease.DisposeAsync())
                .AsTask();

            repeatedClose = Record

                // WHY: The close barrier is released and both probe tasks are drained before the captured lease leaves
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                .ExceptionAsync(async () => await lease.CloseOpenReferenceAsync())
                .AsTask();

            disposalWasImmediate = disposing.IsCompleted;
            closeWasImmediate = repeatedClose.IsCompleted;
            overlap = await Record.ExceptionAsync(async () => unexpected =
                await MySqlGraphSessionLease.OpenAsync(rejectedRental, execution, null, cancellationToken));
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        // WHY: Release before draining even with the pre-fix pending self-dependencies, so the
        // regression fails on its contract assertion rather than hanging native cleanup.
        barrier.Release();

        try
        {
            await closing;
        }
        catch (Exception cleanup)
        {
            if (!ReferenceEquals(failure, cleanup))
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }
        }

        var disposalError = disposing is null
            ? null
            : await disposing;

        var closeError = repeatedClose is null
            ? null
            : await repeatedClose;

        failure = await GraphReadCleanup.CaptureAsync(lease, failure);
        failure = await GraphReadCleanup.CaptureAsync(unexpected, failure);
        GraphReadCleanup.Throw(failure);
        var attemptsBeforeFreshOwner = barrier.CloseAttempts;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before Assert.True(disposalWasImmediate); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        Assert.True(disposalWasImmediate);
        Assert.True(closeWasImmediate);
        Assert.IsType<InvalidOperationException>(disposalError);
        Assert.IsType<InvalidOperationException>(closeError);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(overlap)
                .Reason);

        Assert.Equal(1, attemptsBeforeFreshOwner);
        Assert.Equal(2, barrier.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CloseOpenReferenceAsync_ASynchronous_CloseCallbackCannotPublishAFalseCompletionOrUnlockTheLease(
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

        var interceptor = new ReentrantClose(cancellationToken);
        await using var context = database.CreateContext(interceptor: interceptor);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);
        interceptor.Bind(lease, rental, execution);

        // Act
        await lease.CloseOpenReferenceAsync();

        // WHY: The Act phase deliberately closes lease before await using var fresh = await
        // MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before
        // Assert.IsType<InvalidOperationException>(interceptor.DisposalError); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(interceptor.DisposalError);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(interceptor.OpenError)
                .Reason);

        Assert.Equal(1, interceptor.Reentries);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(AsyncReentryCases))]
    public async Task CloseOpenReferenceAsync_AnAsync_CloseCallbackCannotAwaitItsOwnCloseThroughASecondLifecycleCall(
        string target,
        bool dispose,
        bool caught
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

        var interceptor = new AsyncCloseReentry(dispose, caught);
        await using var context = database.CreateContext(interceptor: interceptor);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);
        interceptor.Bind(lease);
        Exception? scheduleError = null;

        // Act
        var closing = lease.CloseOpenReferenceAsync();

        try
        {
            var reached = await Task
                .WhenAny(closing, interceptor.Reached)
                .WaitAsync(cancellationToken);

            if (!ReferenceEquals(reached, interceptor.Reached))
            {
                await closing;
                throw new InvalidOperationException("The asynchronous close callback was not reached.");
            }
        }
        catch (Exception primary)
        {
            scheduleError = primary;
        }

        // WHY: Release only after CloseOpenReferenceAsync has returned, proving EF's Task was
        // published. The callback breaks an unfixed self-dependency before awaiting it.
        interceptor.Release();
        var closingError = await Record.ExceptionAsync(() => closing);
        var attemptError = interceptor.Attempt is { } attempt
            ? await attempt
            : null;

        var gateError = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphSessionLease.OpenAsync(
                rental,
                execution,
                null,
                cancellationToken);
        });

        // WHY: This explicit lease.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var disposalError = await Record.ExceptionAsync(async () => await lease.DisposeAsync());

        // WHY: Lease is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        var attemptsBeforeFreshOwner = interceptor.CloseAttempts;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before GraphReadCleanup.Throw(scheduleError); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();
        GraphReadCleanup.Throw(scheduleError);

        // Assert
        AssertReentryRejected(interceptor, caught, attemptError, gateError, closingError, disposalError);

        Assert.Equal(1, attemptsBeforeFreshOwner);
        Assert.Equal(2, interceptor.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AssertReentryRejected(
        AsyncCloseReentry interceptor,
        bool caught,
        Exception? attemptError,
        Exception? gateError,
        Exception? closingError,
        Exception? disposalError
    )
    {
        Assert.True(interceptor.AttemptWasImmediate);
        var rejection = Assert.IsType<InvalidOperationException>(interceptor.ReentryError);
        Assert.NotSame(interceptor.CycleFailure, rejection);
        Assert.Same(rejection, attemptError);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(gateError)
                .Reason);

        if (caught)
        {
            Assert.Null(closingError);
            Assert.Null(disposalError);
        }
        else
        {
            Assert.Same(rejection, closingError);
            Assert.Same(rejection, disposalError);
        }
    }
}
