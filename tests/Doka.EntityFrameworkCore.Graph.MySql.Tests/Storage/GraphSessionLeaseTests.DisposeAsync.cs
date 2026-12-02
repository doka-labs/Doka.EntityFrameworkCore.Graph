namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_NativeValidation_AcceptsACompatibleWrapperButStrictReadValidationRejectsIt(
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
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, original, cancellationToken);

        // Act
        // WHY: Ending original precedes the next host-wrapper/context/visibility action (await using var replacement
        // = await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition
        // is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await original!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var ownershipError = Record.Exception(lease.ValidateOwnership);

        // WHY: Record.Exception completes this transaction-wrapper check before the captured lease is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var nativeError = Record.Exception(() => lease.ValidateNativeTransaction());

        // WHY: Record.Exception completes this transaction-wrapper check before the captured lease is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var strictError = Record.Exception(() => lease.ValidateNativeTransaction(requireOriginalWrapper: true));

        // WHY: This explicit lease.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var cleanupError = await Record.ExceptionAsync(async () => await lease.DisposeAsync());
        var answer = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.NotSame(original, replacement);
        Assert.Same(native, replacement!.GetDbTransaction());
        Assert.Null(ownershipError);
        Assert.Null(nativeError);
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(strictError)
                .Reason);

        Assert.Null(cleanupError);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_ADisposalFailure_IsNotRetriedAndDoesNotKeepEitherGateHeld(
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

        var fault = new ConnectionFaults(failOpen: false, failClose: true);
        await using var context = database.CreateContext(interceptor: fault);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // Act
        // WHY: This explicit lease and lease.DisposeAsync call is the lifecycle action whose completion/failure or
        // immediate rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var error = await Record.ExceptionAsync(async () => await lease.DisposeAsync());

        // WHY: The repeated DisposeAsync call is the lifecycle action under test; lexical cleanup cannot replace it.
        // ReSharper disable once DisposeOnUsingVariable
        var repeated = await Record.ExceptionAsync(async () => await lease.DisposeAsync());
        var attemptsBeforeFreshOwner = fault.CloseAttempts;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before Assert.Same(fault.CloseFailure, error); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        Assert.Same(fault.CloseFailure, error);
        Assert.Null(repeated);
        Assert.Equal(1, attemptsBeforeFreshOwner);
        Assert.Equal(2, fault.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Fact]
    public async Task DisposeAsync_AnUninitializedReadAdapter_RejectsWorkAndOwnsNothingToDispose()
    {
        // Arrange
        var read = default(MySqlGraphReadScope);
        var rental = default(GraphContextRental);

        // Act
        var validation = Record.Exception(read.Validate);
        var connection = Record.Exception(() =>
        {
            _ = read.Connection;
        });

        var native = Record.Exception(() =>
        {
            _ = read.NativeConnection;
        });

        var transaction = Record.Exception(() =>
        {
            _ = read.Transaction;
        });

        var rentalValidation = Record.Exception(rental.Validate);
        await read.DisposeAsync();
        await read.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(validation);
        Assert.IsType<InvalidOperationException>(connection);
        Assert.IsType<InvalidOperationException>(native);
        Assert.IsType<InvalidOperationException>(transaction);
        Assert.IsType<InvalidOperationException>(rentalValidation);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_DisposalFirst_PreservesIdempotentReentryAfterAnAsynchronousCloseCallback(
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

        var interceptor = new AsyncCloseReentry(dispose: true, caught: true);
        await using var context = database.CreateContext(interceptor: interceptor);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);
        interceptor.Bind(lease);
        Exception? scheduleError = null;

        // Act
        var disposing = lease

            // WHY: The Act phase deliberately closes lease before .DisposeAsync() and the subsequent
            // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
            // throws.
            // ReSharper disable once DisposeOnUsingVariable
            .DisposeAsync()
            .AsTask();

        try
        {
            var reached = await Task
                .WhenAny(disposing, interceptor.Reached)
                .WaitAsync(cancellationToken);

            if (!ReferenceEquals(reached, interceptor.Reached))
            {
                await disposing;
                throw new InvalidOperationException("The disposing owner's asynchronous callback was not reached.");
            }
        }
        catch (Exception primary)
        {
            scheduleError = primary;
        }

        interceptor.Release();
        var disposalError = await Record.ExceptionAsync(() => disposing);
        var attemptError = interceptor.Attempt is { } attempt
            ? await attempt
            : null;

        var attemptsBeforeFreshOwner = interceptor.CloseAttempts;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before GraphReadCleanup.Throw(scheduleError); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();
        GraphReadCleanup.Throw(scheduleError);

        // Assert
        Assert.True(interceptor.AttemptWasImmediate);
        Assert.Null(interceptor.ReentryError);
        Assert.Null(attemptError);
        Assert.Null(disposalError);
        Assert.Equal(1, attemptsBeforeFreshOwner);
        Assert.Equal(2, interceptor.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
