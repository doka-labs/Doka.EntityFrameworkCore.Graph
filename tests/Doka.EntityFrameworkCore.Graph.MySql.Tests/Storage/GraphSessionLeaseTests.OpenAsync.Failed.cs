namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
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
}
