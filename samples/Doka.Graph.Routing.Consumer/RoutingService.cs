namespace Doka.Graph.Routing.Consumer;

/// <summary>
/// Demonstrates routing terminals without loading a local graph or taking ownership of the Host transaction.
/// </summary>
public sealed class RoutingService
{
    private readonly RoutingGraphContext _host;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="host">The borrowed configured Host context with its required consistent read or mutation
    /// scope.</param>
    public RoutingService(
        RoutingGraphContext host
    )
    {
        _host = host;
    }

    /// <summary>Finds the exact minimum fare through links available at one explicit UTC instant.</summary>
    /// <param name="source">The complete source stop identity.</param>
    /// <param name="target">The complete target stop identity.</param>
    /// <param name="instant">The explicit temporal view instant.</param>
    /// <param name="cancellationToken">The original cancellation signal.</param>
    /// <returns>The proved finite fare optimum or a proved absence.</returns>
    public Task<GraphCostPathResult<long, long, long, decimal>> CheapestAsync(
        long source,
        long target,
        DateTime instant,
        CancellationToken cancellationToken
    ) => _host
        .Graph<RoutingGraph>()
        .InGraph(1L)
        .AsOf(instant)
        .WithCosts(RoutingGraph.Fare)
        .PathsBetween(source, target)
        .MinimumAsync(cancellationToken);

    /// <summary>
    /// Finds an earliest timed journey with explicit optional waiting limits and independent deadlines.
    /// </summary>
    /// <param name="source">The complete source stop identity.</param>
    /// <param name="target">The complete target stop identity.</param>
    /// <param name="readyUtc">The earliest permitted first departure.</param>
    /// <param name="lastDepartureUtc">The optional inclusive first-departure deadline.</param>
    /// <param name="lastArrivalUtc">The independent optional inclusive arrival deadline.</param>
    /// <param name="maximumVisitWait">The optional inclusive per-visit waiting limit.</param>
    /// <param name="maximumTotalWait">The optional inclusive cumulative waiting limit.</param>
    /// <param name="cancellationToken">The original cancellation signal.</param>
    /// <returns>A proved earliest arrival, with hops breaking equal-arrival ties.</returns>
    public Task<GraphJourneyResult<long, long, long>> EarliestAsync(
        long source,
        long target,
        DateTime readyUtc,
        DateTime? lastDepartureUtc,
        DateTime? lastArrivalUtc,
        TimeSpan? maximumVisitWait,
        TimeSpan? maximumTotalWait,
        CancellationToken cancellationToken
    ) => _host
        .Graph<RoutingGraph>()
        .InGraph(1L)
        .JourneysBetween(
            source,
            target,
            RoutingGraph.Profile,
            GraphEdgeAvailabilityRule.AtDeparture,
            JourneyWaiting.Allow(maximumVisitWait, maximumTotalWait))
        .DepartNoEarlierThan(readyUtc)
        .FirstDepartureNoLaterThan(lastDepartureUtc)
        .ArrivalNoLaterThan(lastArrivalUtc)
        .EarliestArrivalAsync(cancellationToken);

    /// <summary>Changes only an explicitly writable fare through the ordinary graph mutation boundary.</summary>
    /// <param name="link">The original link identity.</param>
    /// <param name="fare">The exact nonnegative new fare.</param>
    /// <param name="cancellationToken">The original cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> SetFareAsync(
        long link,
        decimal fare,
        CancellationToken cancellationToken
    ) => _host
        .Graph<RoutingGraph>()
        .InGraph(1L)
        .Structural()
        .Mutations()
        .Edge(link)
        .WithCosts(RoutingGraph.Fare)
        .SetAsync(fare, cancellationToken);

    /// <summary>Withdraws availability while retaining the original link and its Host data.</summary>
    /// <param name="link">The original link identity.</param>
    /// <param name="windows">The exact coverage to withdraw.</param>
    /// <param name="cancellationToken">The original cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> CloseAsync(
        long link,
        GraphWindowSet windows,
        CancellationToken cancellationToken
    ) => _host
        .Graph<RoutingGraph>()
        .InGraph(1L)
        .Structural()
        .Mutations()
        .Edge(link)
        .Availability
        .WithdrawAsync(windows, cancellationToken);
}
