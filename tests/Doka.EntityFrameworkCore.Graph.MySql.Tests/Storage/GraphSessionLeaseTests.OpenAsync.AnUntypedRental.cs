namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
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
}
