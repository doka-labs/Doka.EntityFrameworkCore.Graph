namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>
    /// Budget stops remain unknown, exact terminals fail and canceled calls preserve their original signal.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task
        ExploreEarliestArrivalAsync_ExplorationBudget_CancelAndDisposedRentalPreservePublicFailureContracts(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = RoutingConsumerSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 })
            .JourneysBetween(
                1,
                4,
                RoutingGraph.Fixed,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(RoutingConsumerSeed.Epoch);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var explored = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exact = await Record.ExceptionAsync(() => query.EarliestArrivalAsync(cancellationToken));
        var cancellation = await Record.ExceptionAsync(() => query.ExistsAsync(canceled.Token));
        var recovered = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .ExistsAsync(cancellationToken);

        await host.DisposeAsync();
        var disposed = Record.Exception(() => query.InspectSupport(GraphJourneyObjective.Any));

        // Assert

        Assert.False(explored.IsComplete);
        Assert.Null(explored.Result);
        Assert.Equal(GraphStopReason.RetainedStateLimit, explored.StopReason);
        Assert.IsType<GraphBudgetExceededException>(exact);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false)
                .CancellationToken);

        Assert.True(recovered);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(disposed)
                .Code);
    }
}
