namespace Doka.Graph;

/// <summary>Qualifies a fastest-journey proof at the latest permitted first departure.</summary>
internal static class GraphJourneyDelay
{
    /// <summary>Restricts one unbudgeted attempt to a single clock while retaining the arrival deadline.</summary>
    internal static GraphJourneyRequest? Latest(
        GraphJourneyRequest request,
        GraphExecutionScope execution,
        IGraphJourneyAvailabilitySource? start
    )
    {
        if (request is not
            {
                Objective: GraphJourneyObjective.Fastest, StartMode: GraphJourneyStartMode.AtOrAfter,
                WaitMode: GraphJourneyWaitMode.Allowed, MaximumWaitPerVisit: null, MaximumTotalWait: null,
                LatestFirstDepartureUtc: { } latest, LatestArrivalUtc: { } deadline,
            }
            || latest <= request.ReferenceTimeUtc
            || latest > deadline
            || execution.HasElapsedTimeLimit
            || execution.RemainingTransitions is not null
            || execution.RemainingRetainedRecords is not null
            || !CanShift(start, deadline))
        {
            return null;
        }

        return new GraphJourneyRequest(
            latest,
            GraphJourneyStartMode.Exact,
            request.WaitMode,
            request.Objective,
            latestFirstDeparture: latest,
            latestArrival: deadline,
            edgeAvailabilityRule: request.EdgeAvailabilityRule);
    }

    /// <summary>Checks each discovered alternative before exposing it to the restricted search.</summary>
    internal static bool CanShift<TNodeKey, TEdgeKey>(
        in GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> edge,
        DateTime deadline
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        // WHY: Any better or shorter tied journey can shift all its instants by the same delay.
        // Its arrival then cannot exceed the restricted winner's arrival. Every improving prefix
        // must therefore be covered by the ordinary best-first proof, including alternative edges.
        // A recursive pattern would copy the readonly edge struct passed by reference; direct getters
        // keep the check on the borrowed facts.
        // ReSharper disable once MergeIntoPattern
        return edge.ConstantDuration is { Ticks: >= 0 }
            && edge.DurationSource is null
            && CanShift(edge.Availability, deadline)
            && CanShift(edge.Target.Availability, deadline);
    }

    private static bool CanShift(
        IGraphJourneyAvailabilitySource? availability,
        DateTime deadline
    ) => availability is null
        || (availability is GraphWindowSetAvailabilitySource finite && finite.RemainsOpenThrough(deadline));
}
