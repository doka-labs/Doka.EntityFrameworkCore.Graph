namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the real shared lease before typed graph binding and across native ownership failures.</summary>
public sealed class GraphSessionLeaseTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphSessionLeaseTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> OverlapCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> AsyncReentryCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AnUntypedRental_OpensAndReleasesExactlyItsOwnNativeConnectionReference(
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
        var connection = context.Database.GetDbConnection();
        var rental = GraphContextRental.Capture(context, context.Model);
        var beforeOpen = connection.State;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);
        lease.ValidateOwnership();
        lease.ValidateNativeTransaction();
        var sameConnection = ReferenceEquals(connection, lease.NativeConnection);
        var answer = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);

        // WHY: The Act phase deliberately closes lease before var afterClose = connection.State; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        var afterClose = connection.State;

        // WHY: The Act phase deliberately closes lease before await using var second = await
        // MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await using var second = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes second before Assert.Same(context, rental.Context); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await second.DisposeAsync();

        // Assert
        Assert.Same(context, rental.Context);
        Assert.Equal(ConnectionState.Closed, beforeOpen);
        Assert.True(sameConnection);
        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Equal(ConnectionState.Closed, afterClose);
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(OverlapCases))]
    public async Task OpenAsync_NativeAndReadConsumers_ShareBothExistingOperationGates(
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

        await using var first = database.CreateContext();
        await using var other = database.CreateContext();
        await using var transaction = await first.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var rejected = sharedConnection
            ? other
            : first;

        IDbContextTransaction? borrowed = null;

        if (sharedConnection)
        {
            other.Database.SetDbConnection(first.Database.GetDbConnection(), contextOwnsConnection: false);
            borrowed = await other.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);
        }

        await using var borrowedCleanup = borrowed;
        var binding = rejected
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var originalRental = GraphContextRental.Capture(first, first.Model);
        var rejectedRental = GraphContextRental.Capture(rejected, rejected.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var held = await MySqlGraphSessionLease.OpenAsync(
            originalRental,
            execution,
            transaction,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var readError = await Record.ExceptionAsync(async () =>
            await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken));

        var nativeError = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(
                rejectedRental,
                execution,
                rejected.Database.CurrentTransaction,
                cancellationToken));

        var originalError = Record.Exception(held.ValidateOwnership);

        // WHY: The Act phase deliberately closes held before await using var fresh = await
        // MySqlGraphSessionLease.OpenAsync( and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await held.DisposeAsync();
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            rejectedRental,
            execution,
            rejected.Database.CurrentTransaction,
            cancellationToken);

        // WHY: The Act phase deliberately closes fresh before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(readError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(nativeError)
                .Reason);

        Assert.Null(originalError);
        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, first.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            first.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
        var blocked = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(rental, execution, transaction, cancellationToken));

        var afterReferenceClose = context.Database.GetDbConnection()
            .State;

        // WHY: Held and held is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        await held.DisposeAsync();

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

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_SequentialCompatibleWrappersInDifferentContexts_CanUseTheSameNativeTransaction(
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

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        await first.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)first.Database.GetDbConnection();
        second.Database.SetDbConnection(connection, contextOwnsConnection: false);
        await using var native = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var firstWrapper = await first.Database.UseTransactionAsync(native, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var firstRental = GraphContextRental.Capture(first, first.Model);
        var secondRental = GraphContextRental.Capture(second, second.Model);

        // Act
        await using var firstLease = await MySqlGraphSessionLease.OpenAsync(
            firstRental,
            execution,
            firstWrapper,
            cancellationToken);

        firstLease.ValidateNativeTransaction();

        // WHY: The Act phase deliberately closes firstLease before await using var secondWrapper = await
        // second.Database.UseTransactionAsync(native, cancellationToken); and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await firstLease.DisposeAsync();
        await using var secondWrapper = await second.Database.UseTransactionAsync(native, cancellationToken);
        await using var secondLease = await MySqlGraphSessionLease.OpenAsync(
            secondRental,
            execution,
            secondWrapper,
            cancellationToken);

        secondLease.ValidateNativeTransaction();
        var sameNative = ReferenceEquals(
            firstLease.Transaction!.GetDbTransaction(),
            secondLease.Transaction!.GetDbTransaction());

        // WHY: The Act phase deliberately closes secondLease before var answer = await
        // GraphTemporaryWorksetTests.ScalarAsync(second, "SELECT 1", cancellationToken); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await secondLease.DisposeAsync();
        var answer = await GraphTemporaryWorksetTests.ScalarAsync(second, "SELECT 1", cancellationToken);

        // Assert
        Assert.NotSame(firstWrapper, secondWrapper);
        Assert.True(sameNative);
        Assert.Same(native, firstWrapper!.GetDbTransaction());
        Assert.Same(native, secondWrapper!.GetDbTransaction());
        Assert.Same(connection, native.Connection);
        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
    public async Task OpenAsync_AChangedExpectedTransaction_IsRejectedBeforeOpeningOrAcquiringAnOwner(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken));

        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            rental,
            execution,
            transaction,
            cancellationToken);

        // WHY: The Act phase deliberately closes fresh before var stillOwned = ReferenceEquals(transaction,
        // context.Database.CurrentTransaction); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();
        var stillOwned = ReferenceEquals(transaction, context.Database.CurrentTransaction);

        // WHY: Ending transaction precedes the next host-wrapper/context/visibility action (Assert.Equal(); this
        // native identity transition is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.True(stillOwned);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AFailedNative_OpenReleasesBothGatesAndPreservesTheOriginalFailure(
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

        var fault = new ConnectionFaults(failOpen: true, failClose: false);
        await using var context = database.CreateContext(interceptor: fault);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken));

        var afterFailure = context.Database.GetDbConnection()
            .State;

        await using var fresh = await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken);

        // WHY: The Act phase deliberately closes fresh before Assert.Same(fault.OpenFailure, error); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        Assert.Same(fault.OpenFailure, error);
        Assert.Equal(ConnectionState.Closed, afterFailure);
        Assert.Equal(2, fault.OpenAttempts);
        Assert.Equal(1, fault.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_APost_OpenBudgetFailureCompensatesItsReferenceAndReleasesBothGates(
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
        var connection = context.Database.GetDbConnection();
        var rental = GraphContextRental.Capture(context, context.Model);
        var clock = new OpenConnectionClock(connection);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) },
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken));

        var afterFailure = connection.State;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            rental,
            new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
            null,
            cancellationToken);

        // WHY: The Act phase deliberately closes fresh before var budget =
        // Assert.IsType<GraphBudgetExceededException>(error); and the subsequent native-state/cleanup assertions; the
        // using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.Equal(ConnectionState.Closed, afterFailure);
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_Failed_OpenCompensationRetainsBothOriginalAndIndependentCleanupObjects(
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
        var connection = context.Database.GetDbConnection();
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) },
            new OpenConnectionClock(connection),
            observations: null,
            cancellationToken: cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(rental, execution, null, cancellationToken));

        var afterFailure = connection.State;
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            rental,
            new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
            null,
            cancellationToken);

        // WHY: The Act phase deliberately closes fresh before var aggregate =
        // Assert.IsType<AggregateException>(error); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();

        // Assert
        var aggregate = Assert.IsType<AggregateException>(error);
        Assert.Collection(
            aggregate.InnerExceptions,
            primary => Assert.True(
                execution.IsOwnedBudgetFailure(
                    Assert.IsType<GraphBudgetExceededException>(primary))),
            cleanup => Assert.Same(fault.CloseFailure, cleanup));

        Assert.Equal(ConnectionState.Open, afterFailure);
        Assert.Equal(2, fault.CloseAttempts);
        Assert.Equal(ConnectionState.Closed, connection.State);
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

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AStaleUntypedRental_CannotOpenOrIncrementTheNextPoolRentalConnection(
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

        var services = new ServiceCollection();

        // WHY: The local provider and all pooled rentals are disposed before the enclosing database.
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContextPool<NativeContext>(options => database.ConfigureOptions(options, false, true), 1);
        await using var provider = services.BuildServiceProvider();
        var firstScope = provider.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<NativeContext>();
        var stale = GraphContextRental.Capture(first, first.Model);
        var originalId = first.ContextId;
        await firstScope.DisposeAsync();
        await using var secondScope = provider.CreateAsyncScope();
        var second = secondScope.ServiceProvider.GetRequiredService<NativeContext>();
        await second.Database.OpenConnectionAsync(cancellationToken);
        var currentId = second.ContextId;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);

        // Act
        var guardError = Record.Exception(stale.Validate);
        var openError = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(stale, execution, null, cancellationToken));

        var answer = await GraphTemporaryWorksetTests.ScalarAsync(second, "SELECT 1", cancellationToken);
        await using var fresh = await MySqlGraphSessionLease.OpenAsync(
            GraphContextRental.Capture(second, second.Model),
            execution,
            null,
            cancellationToken);

        // WHY: The Act phase deliberately closes fresh before await second.Database.CloseConnectionAsync(); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await fresh.DisposeAsync();
        await second.Database.CloseConnectionAsync();

        // Assert
        Assert.Same(first, second);
        Assert.NotEqual(originalId, currentId);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(guardError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(openError)
                .Code);

        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Equal(
            ConnectionState.Closed,
            second.Database.GetDbConnection()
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
        var closing = lease
            .CloseOpenReferenceAsync()
            .AsTask();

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
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Capture_CapturingAForeignExpectedModel_RejectsWithoutOpeningTheActualContext(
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
        var actual = context.Model;
        var foreign = new ModelBuilder().FinalizeModel();
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this foreign-model check before the enclosing context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = GraphContextRental.Capture(context, foreign);
        });

        var rental = GraphContextRental.Capture(context, actual);
        rental.Validate();

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Same(context, rental.Context);
        Assert.Same(actual, context.Model);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(database.Probe.Commands);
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
        var closing = lease
            .CloseOpenReferenceAsync()
            .AsTask();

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

        Assert.Equal(1, attemptsBeforeFreshOwner);
        Assert.Equal(2, interceptor.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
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

    /// <summary>Resumes a real EF callback only after the native close Task has been published to its caller.</summary>
    private sealed class AsyncCloseReentry : DbConnectionInterceptor
    {
        private readonly bool _caught;
        private readonly bool _dispose;

        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private MySqlGraphSessionLease? _lease;

        public AsyncCloseReentry(
            bool dispose,
            bool caught
        )
        {
            _dispose = dispose;
            _caught = caught;
        }

        internal Task Reached => _reached.Task;
        internal Task<Exception?>? Attempt { get; private set; }
        internal bool AttemptWasImmediate { get; private set; }
        internal Exception? ReentryError { get; private set; }
        internal int CloseAttempts { get; private set; }

        internal Exception CycleFailure { get; } = new InvalidOperationException(
            "The lifecycle call depends on the same close whose callback is awaiting it.");

        internal void Bind(
            MySqlGraphSessionLease lease
        ) => _lease = lease;

        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_lease is not { } lease)
            {
                return result;
            }

            _lease = null;
            _reached.TrySetResult();
            await _released.Task;

            // WHY: Both this callback and the test drain the same recorded outcome, so materialize once.
            Attempt = _dispose
                ? Record
                    .ExceptionAsync(async () => await lease.DisposeAsync())
                    .AsTask()
                : Record
                    .ExceptionAsync(async () => await lease.CloseOpenReferenceAsync())
                    .AsTask();

            AttemptWasImmediate = Attempt.IsCompleted;

            if (!AttemptWasImmediate)
            {
                // WHY: Under the unfixed owner this Task awaits our own callback. Fault the outer
                // close, then let the test drain both Tasks; never use a timeout to escape the cycle.
                throw CycleFailure;
            }

            ReentryError = await Attempt;

            if (!_caught)
            {
                GraphReadCleanup.Throw(ReentryError);
            }

            return result;
        }
    }

    /// <summary>Pauses the actual EF close attempt without creating another native command or reader.</summary>
    private sealed class CloseBarrier : DbConnectionInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal int CloseAttempts { get; private set; }

        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (CloseAttempts == 1)
            {
                _reached.TrySetResult();
                await _released.Task;
            }

            return result;
        }
    }

    /// <summary>Reenters from EF's synchronous close-start interval before the real close Task is published.</summary>
    private sealed class ReentrantClose : DbConnectionInterceptor
    {
        private readonly CancellationToken _cancellationToken;

        private GraphExecutionScope? _execution;
        private MySqlGraphSessionLease? _lease;
        private GraphContextRental _rental;

        public ReentrantClose(
            CancellationToken cancellationToken
        )
        {
            _cancellationToken = cancellationToken;
        }

        internal Exception? DisposalError { get; private set; }
        internal Exception? OpenError { get; private set; }
        internal int Reentries { get; private set; }

        internal void Bind(
            MySqlGraphSessionLease lease,
            GraphContextRental rental,
            GraphExecutionScope execution
        )
        {
            _lease = lease;
            _rental = rental;
            _execution = execution;
        }

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            if (_lease is { } lease)
            {
                _lease = null;
                Reentries++;
                DisposalError = await Record.ExceptionAsync(async () => await lease.DisposeAsync());
                OpenError = await Record.ExceptionAsync(async () =>
                    await MySqlGraphSessionLease.OpenAsync(
                        _rental,
                        _execution ?? throw new InvalidOperationException("The reentry fixture has no execution."),
                        null,
                        _cancellationToken));
            }

            return result;
        }
    }

    /// <summary>Fails one actual EF connection boundary, then allows independent gate-recovery probes.</summary>
    private sealed class ConnectionFaults : DbConnectionInterceptor
    {
        private bool _failClose;
        private bool _failOpen;

        internal ConnectionFaults(
            bool failOpen,
            bool failClose
        )
        {
            _failOpen = failOpen;
            _failClose = failClose;
        }

        internal Exception OpenFailure { get; } = new InvalidOperationException("Lease open boundary failed.");
        internal Exception CloseFailure { get; } = new InvalidOperationException("Lease close boundary failed.");
        internal int OpenAttempts { get; private set; }
        internal int CloseAttempts { get; private set; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenAttempts++;

            if (_failOpen)
            {
                _failOpen = false;
                throw OpenFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_failClose)
            {
                _failClose = false;
                throw CloseFailure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Expires only after the actual native open; it imposes no wall-clock performance threshold.</summary>
    private sealed class OpenConnectionClock : TimeProvider
    {
        private readonly DbConnection _connection;

        private bool _opened;

        public OpenConnectionClock(
            DbConnection connection
        )
        {
            _connection = connection;
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            _opened |= _connection.State is ConnectionState.Open;

            return _opened
                ? 1
                : 0;
        }
    }
}
