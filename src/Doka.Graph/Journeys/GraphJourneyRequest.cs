namespace Doka.Graph;

/// <summary>Selects whether the first actual traversal starts exactly at readiness or may start later.</summary>
[PublicAPI]
public enum GraphJourneyStartMode
{
    /// <summary>Require the first actual departure to equal the reference time.</summary>
    Exact,

    /// <summary>Permit a first departure at or after the reference time.</summary>
    AtOrAfter,
}

/// <summary>Selects whether a completed intermediate visit may wait before its next traversal.</summary>
[PublicAPI]
public enum GraphJourneyWaitMode
{
    /// <summary>Allow waiting subject to every independently present visit and total constraint.</summary>
    Allowed,

    /// <summary>Require each intermediate departure to equal that visit's arrival.</summary>
    Forbidden,
}

/// <summary>Identifies the requested temporal proof, independently of the algorithm used to obtain it.</summary>
[PublicAPI]
public enum GraphJourneyObjective
{
    /// <summary>Prove existence without requiring a reconstructed witness.</summary>
    Existence,

    /// <summary>Return one complete admissible timed witness without an optimization promise.</summary>
    Any,

    /// <summary>Minimize arrival, then original edge count.</summary>
    EarliestArrival,

    /// <summary>Minimize arrival minus first actual departure, then original edge count.</summary>
    Fastest,
}

/// <summary>Owns immutable journey semantics without creating an execution clock or a planning horizon.</summary>
[PublicAPI]
public sealed class GraphJourneyRequest
{
    /// <summary>Resolves external time inputs once through the existing mapping time policy.</summary>
    /// <param name="referenceTime">Readiness and the reference instant for a zero-edge result.</param>
    /// <param name="startMode">The explicit first-departure rule.</param>
    /// <param name="waitMode">The explicit intermediate waiting rule.</param>
    /// <param name="objective">The requested proof and, where applicable, time and hop optimum.</param>
    /// <param name="maximumWaitPerVisit">An optional inclusive per-visit wait limit.</param>
    /// <param name="maximumTotalWait">An optional inclusive cumulative intermediate wait limit.</param>
    /// <param name="latestFirstDeparture">An optional inclusive bound on the first actual departure.</param>
    /// <param name="latestArrival">An independently optional inclusive final-arrival bound.</param>
    /// <param name="edgeAvailabilityRule">The rule used when an edge supplies no explicit override.</param>
    /// <param name="timePolicy">Input interpretation; request instants retain all their ticks.</param>
    public GraphJourneyRequest(
        DateTime referenceTime,
        GraphJourneyStartMode startMode,
        GraphJourneyWaitMode waitMode,
        GraphJourneyObjective objective,
        TimeSpan? maximumWaitPerVisit = null,
        TimeSpan? maximumTotalWait = null,
        DateTime? latestFirstDeparture = null,
        DateTime? latestArrival = null,
        GraphEdgeAvailabilityRule edgeAvailabilityRule = GraphEdgeAvailabilityRule.AtDeparture,
        GraphTimePolicy? timePolicy = null
    )
    {
        if (startMode is not (GraphJourneyStartMode.Exact or GraphJourneyStartMode.AtOrAfter))
        {
            throw new ArgumentOutOfRangeException(nameof(startMode));
        }

        if (waitMode is not (GraphJourneyWaitMode.Allowed or GraphJourneyWaitMode.Forbidden))
        {
            throw new ArgumentOutOfRangeException(nameof(waitMode));
        }

        ValidateObjective(objective);

        GraphJourneyValueRules.ValidateOptionalNonnegative(maximumWaitPerVisit, nameof(maximumWaitPerVisit));
        GraphJourneyValueRules.ValidateOptionalNonnegative(maximumTotalWait, nameof(maximumTotalWait));
        GraphJourneyValueRules.ValidateAvailabilityRule(edgeAvailabilityRule, nameof(edgeAvailabilityRule));

        var policy = timePolicy ?? GraphTimePolicy.Ticks;
        ReferenceTimeUtc = policy.ToUtc(referenceTime);
        LatestFirstDepartureUtc = latestFirstDeparture is { } departure
            ? policy.ToUtc(departure)
            : null;

        LatestArrivalUtc = latestArrival is { } arrival
            ? policy.ToUtc(arrival)
            : null;

        StartMode = startMode;
        WaitMode = waitMode;
        Objective = objective;
        MaximumWaitPerVisit = maximumWaitPerVisit;
        MaximumTotalWait = maximumTotalWait;
        EdgeAvailabilityRule = edgeAvailabilityRule;
    }

    /// <summary>Gets exact UTC readiness, without treating initial delay as intermediate waiting.</summary>
    public DateTime ReferenceTimeUtc { get; }

    /// <summary>Gets the first-departure rule.</summary>
    public GraphJourneyStartMode StartMode { get; }

    /// <summary>Gets the intermediate waiting rule.</summary>
    public GraphJourneyWaitMode WaitMode { get; }

    /// <summary>Gets the requested proof.</summary>
    public GraphJourneyObjective Objective { get; }

    /// <summary>Gets the optional inclusive per-visit wait bound.</summary>
    public TimeSpan? MaximumWaitPerVisit { get; }

    /// <summary>Gets the optional inclusive cumulative intermediate wait bound.</summary>
    public TimeSpan? MaximumTotalWait { get; }

    /// <summary>Gets the optional inclusive first actual departure bound.</summary>
    public DateTime? LatestFirstDepartureUtc { get; }

    /// <summary>Gets the optional inclusive final-arrival bound.</summary>
    public DateTime? LatestArrivalUtc { get; }

    /// <summary>Gets the edge rule used in the absence of an explicit per-edge rule.</summary>
    public GraphEdgeAvailabilityRule EdgeAvailabilityRule { get; }

    internal static void ValidateObjective(
        GraphJourneyObjective objective
    )
    {
        if (objective is not (GraphJourneyObjective.Existence
            or GraphJourneyObjective.Any
            or GraphJourneyObjective.EarliestArrival
            or GraphJourneyObjective.Fastest))
        {
            throw new ArgumentOutOfRangeException(nameof(objective));
        }
    }
}
