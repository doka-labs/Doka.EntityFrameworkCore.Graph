namespace Doka.Graph;

/// <summary>Preserves a proved departure piece without collapsing different phases into one minimum.</summary>
internal readonly record struct GraphJourneyBoundaryFamily(
    GraphJourneyTickInterval Range,
    GraphDurationContribution Duration,
    BigInteger? ThroughEnd,
    bool RequiresAnotherHop
);

/// <summary>Retains one classified exact lower pair without materializing an unprojectable state.</summary>
internal readonly record struct GraphJourneyBoundaryCandidate(
    GraphJourneyPriority Priority,
    bool Duration
);

/// <summary>Owns the shared pure lifted bounds for ordinary and deferred wide-family work.</summary>
internal static class GraphJourneyBoundaryAnalysis
{
    /// <summary>Finds the least surviving arrival/duration range pair using the original exact family.</summary>
    internal static GraphJourneyBoundaryCandidate? Minimum<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        GraphJourneyRequest request,
        in GraphJourneyBoundaryFamily family,
        GraphJourneyTemporalRange? target = null,
        GraphExecutionObservations? observations = null
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
        => Least(
            Find(in parent, request, in family, false, target, observations),
            Find(in parent, request, in family, true, target, observations));

    /// <summary>Computes a lifted minimum over native departures while keeping arrival arithmetic wide.</summary>
    internal static GraphJourneyPriority MinimumPriority<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        GraphJourneyRequest request,
        GraphJourneyTickInterval range,
        in GraphDurationContribution duration,
        GraphExecutionObservations? observations = null
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var endpoint = GraphJourneyTickIntervals.BestEndpoint(
            range,
            in duration,
            parent.IsInitial && request.Objective is GraphJourneyObjective.Fastest,
            observations);

        var arrival = endpoint
            + GraphDurationArithmetic.EvaluateTicks(
                duration.Function,
                endpoint,
                duration.OriginShift);

        var first = parent.IsInitial
            ? endpoint
            : parent.FirstDeparture;

        var primary = request.Objective is GraphJourneyObjective.Fastest
            ? arrival - first
            : arrival;

        observations?.ObserveMagnitude(GraphObservationNumeric.PriorityPrimary, primary);

        return new GraphJourneyPriority(primary, NextHops(parent.Hops));
    }

    private static GraphJourneyBoundaryCandidate? Find<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        GraphJourneyRequest request,
        in GraphJourneyBoundaryFamily family,
        bool duration,
        GraphJourneyTemporalRange? target,
        GraphExecutionObservations? observations
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var function = family.Duration;
        var range = GraphJourneyTickIntervals.Solve(
            family.Range,
            in function,
            target,
            maximumArrival: request.LatestArrivalUtc?.Ticks,
            minimumArrival: duration
                ? null
                : (BigInteger)DateTime.MaxValue.Ticks + 1,
            throughEnd: family.ThroughEnd,
            maximumDuration: duration
                ? null
                : long.MaxValue,
            minimumDuration: duration
                ? (BigInteger)long.MaxValue + 1
                : null,
            observations: observations);

        if (range is not { } actual)
        {
            return null;
        }

        var minimum = MinimumPriority(in parent, request, actual, in function, observations);

        if (family.RequiresAnotherHop)
        {
            minimum = minimum with { Hops = NextHops(minimum.Hops) };
        }

        return new GraphJourneyBoundaryCandidate(minimum, duration);
    }

    /// <summary>Combines exact summaries without changing the classification of an equal first pair.</summary>
    internal static GraphJourneyBoundaryCandidate? Least(
        GraphJourneyBoundaryCandidate? first,
        GraphJourneyBoundaryCandidate? second
    )
    {
        if (first is not { } left)
        {
            return second;
        }

        return second is not { } right || left.Priority.CompareTo(right.Priority) <= 0
            ? first
            : second;
    }

    private static long NextHops(
        long hops
    )
    {
        if (hops == long.MaxValue)
        {
            throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable);
        }

        return hops + 1;
    }
}
