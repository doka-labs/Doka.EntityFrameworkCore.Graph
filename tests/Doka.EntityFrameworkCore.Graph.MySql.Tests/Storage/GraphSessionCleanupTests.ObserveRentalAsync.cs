namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionCleanupTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveRentalAsync_StaleReadScopeCleanup_CannotCloseOrDecrementANewPoolRentalConnection(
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

        async Task<(NativeContext First, NativeContext Second, DbContextId FirstRental, DbContextId SecondRental,
            Exception? CleanupError, ConnectionState AfterCleanup, Exception? CommandError, object? Answer, long
            FreshKey, ConnectionState[] HostCloses, Exception? DeferredCleanupError)> ObserveRentalAsync(
            bool cleanupBeforeObservation,
            CancellationToken operationCancellationToken
        )
        {
            var services = new ServiceCollection();

            // WHY: The local provider and all pooled rentals are disposed before the enclosing database.
            // ReSharper disable once AccessToDisposedClosure
            services.AddDbContextPool<NativeContext>(options => database.ConfigureOptions(options, false, true), 1);
            await using var provider = services.BuildServiceProvider();
            var firstLease = provider.CreateAsyncScope();
            var first = firstLease.ServiceProvider.GetRequiredService<NativeContext>();
            var binding = first
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding;

            var firstRental = first.ContextId;
            await first.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, operationCancellationToken);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), operationCancellationToken);
            var stale = await MySqlGraphReadScope.OpenAsync(binding, execution, true, operationCancellationToken);
            await firstLease.DisposeAsync();
            await using var secondLease = provider.CreateAsyncScope();
            var second = secondLease.ServiceProvider.GetRequiredService<NativeContext>();
            await second.Database.OpenConnectionAsync(operationCancellationToken);
            var secondRental = second.ContextId;
            var cleanupError = cleanupBeforeObservation
                ? await Record.ExceptionAsync(async () => await stale.DisposeAsync())
                : null;

            var stateAfterCleanup = second.Database.GetDbConnection()
                .State;

            await using var command = second
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = "SELECT 1";
            object? answer = null;
            var commandError = await Record.ExceptionAsync(async ()
                => answer = await command.ExecuteScalarAsync(operationCancellationToken));

            var fresh = second
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Reference;

            List<ConnectionState> closeStates = [];

            // WHY: These are the transaction, graph lease and new-rental opens; none of the raw probes opens EF.
            for (var close = 0; close < 3; close++)
            {
                await second.Database.CloseConnectionAsync();
                var state = second.Database.GetDbConnection()
                    .State;

                closeStates.Add(state);

                if (state is ConnectionState.Closed)
                {
                    break;
                }
            }

            var deferredCleanupError = cleanupBeforeObservation
                ? null
                : await Record.ExceptionAsync(async () => await stale.DisposeAsync());

            return (first, second, firstRental, secondRental, cleanupError, stateAfterCleanup, commandError, answer,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                fresh.Key, closeStates.ToArray(), deferredCleanupError);
        }

        // Act
        var baseline = await ObserveRentalAsync(
            cleanupBeforeObservation: false,
            operationCancellationToken: cancellationToken);

        var subject = await ObserveRentalAsync(
            cleanupBeforeObservation: true,
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Same(baseline.First, baseline.Second);
        Assert.Same(subject.First, subject.Second);
        Assert.NotEqual(baseline.FirstRental, baseline.SecondRental);
        Assert.NotEqual(subject.FirstRental, subject.SecondRental);
        Assert.Null(baseline.CleanupError);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(baseline.DeferredCleanupError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(subject.CleanupError)
                .Code);

        Assert.Equal(ConnectionState.Open, baseline.AfterCleanup);
        Assert.Equal(ConnectionState.Open, subject.AfterCleanup);
        Assert.Null(baseline.CommandError);
        Assert.Null(subject.CommandError);
        Assert.Equal(1, Convert.ToInt32(baseline.Answer, CultureInfo.InvariantCulture));
        Assert.Equal(1, Convert.ToInt32(subject.Answer, CultureInfo.InvariantCulture));
        Assert.Equal(7, baseline.FreshKey);
        Assert.Equal(7, subject.FreshKey);
        Assert.Contains(ConnectionState.Closed, baseline.HostCloses);
        Assert.Equal(baseline.HostCloses.Length, subject.HostCloses.Length);
        Assert.Equal(baseline.HostCloses, subject.HostCloses);
    }
}
