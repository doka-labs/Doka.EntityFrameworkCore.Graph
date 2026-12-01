namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Checks actual-owner budget stops, cancellation and borrowed-rental lifetime.</summary>
    /// <param name="target">The actual native target.</param>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ExploreEarliestArrivalAsync_JourneyBudgetsCancellationAndLifetime_UseTheActualOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "ties"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "ties", cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 });

        var query = scope
            .JourneysBetween(
                1,
                3,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch);

        // Act
        var exploration = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exact = await Assert.ThrowsAsync<GraphBudgetExceededException>(() =>
            query.EarliestArrivalAsync(cancellationToken));

        var transitionScope = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var zero = await transitionScope
            .JourneysBetween(
                1,
                1,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FindAsync(cancellationToken);

        var transition = await transitionScope
            .JourneysBetween(
                1,
                3,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .ExploreFastestAsync(cancellationToken);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            query.ExistsAsync(canceled.Token));

        Assert.Same(transaction, context.Database.CurrentTransaction);

        // WHY: Dispose the Host context before asserting the reused journey description rejects support inspection.
        // ReSharper disable once DisposeOnUsingVariable
        await context.DisposeAsync();

        // Assert
        Assert.True(zero.Exists);
        Assert.Empty(zero.Journey!);
        Assert.Equal(GraphStopReason.TransitionLimit, transition.StopReason);
        Assert.False(exploration.IsComplete);
        Assert.Equal(GraphStopReason.RetainedStateLimit, exploration.StopReason);
        Assert.Null(exploration.Result);
        Assert.Equal(GraphStopReason.RetainedStateLimit, exact.StopReason);
        Assert.Equal(canceled.Token, cancellation.CancellationToken);
        var lifetime = Assert.Throws<GraphException>(() => query.InspectSupport(GraphJourneyObjective.Any));
        Assert.Equal(GraphErrorCode.LifetimeExpired, lifetime.Code);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
