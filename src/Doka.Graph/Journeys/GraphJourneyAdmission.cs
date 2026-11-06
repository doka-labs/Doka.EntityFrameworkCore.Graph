namespace Doka.Graph;

/// <summary>Owns concrete temporal admission; every caller first owns its actual examination credit.</summary>
internal static class GraphJourneyAdmission
{
    internal static GraphJourneyTickInterval? DepartureDomain<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        GraphJourneyRequest request,
        bool translateInitial
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        BigInteger first = parent.Arrival;
        BigInteger last = DateTime.MaxValue.Ticks;

        if (parent.IsInitial)
        {
            if (request.StartMode is GraphJourneyStartMode.Exact || translateInitial)
            {
                last = first;
            }

            if (request.LatestFirstDepartureUtc is { } deadline)
            {
                last = BigInteger.Min(last, deadline.Ticks);
            }
        }
        else
        {
            if (request.WaitMode is GraphJourneyWaitMode.Forbidden)
            {
                last = first;
            }

            if (parent.Node.MinimumTransfer is { } minimum)
            {
                first += minimum.Ticks;
            }

            if (parent.Node.MaximumStay is { } local)
            {
                last = BigInteger.Min(last, (BigInteger)parent.Arrival + local.Ticks);
            }

            if (request.MaximumWaitPerVisit is { } maximum)
            {
                last = BigInteger.Min(last, (BigInteger)parent.Arrival + maximum.Ticks);
            }

            if (request.MaximumTotalWait is { } total)
            {
                last = BigInteger.Min(last, (BigInteger)parent.Arrival + total.Ticks - parent.TotalWait);
            }
        }

        return first <= last
            ? new GraphJourneyTickInterval((long)first, (long)last)
            : null;
    }

    /// <summary>Evaluates one admitted integer without duplicating duration interpretation or ceiling.</summary>
    internal static bool Evaluate<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        GraphJourneyRequest request,
        in GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> edge,
        in GraphDurationContribution contribution,
        GraphJourneyWindowEvidence sourceWindow,
        GraphJourneyWindowEvidence edgeWindow,
        GraphJourneyWindowEvidence targetWindow,
        long departure,
        out long arrival,
        out long waiting
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        arrival = 0;
        waiting = parent.IsInitial
            ? 0
            : departure - parent.Arrival;

        var domain = DepartureDomain(in parent, request, false);

        if (domain is not { } allowed
            || !allowed.Contains(departure)
            || !Contains(sourceWindow.Known, departure)
            || !Contains(edgeWindow.Known, departure)
            || (!parent.IsInitial && !Contains(sourceWindow.Known, parent.Arrival)))
        {
            return false;
        }

        edge.ValidateDurationSelection();
        var duration = GraphDurationArithmetic.EvaluateTicks(
            contribution.Function,
            departure,
            contribution.OriginShift);

        var computed = departure + duration;
        var rule = edge.AvailabilityRule ?? request.EdgeAvailabilityRule;

        if ((request.LatestArrivalUtc is { } deadline && computed > deadline.Ticks)
            || (rule is GraphEdgeAvailabilityRule.Throughout
                && computed > edgeWindow.Known.EndExclusive))
        {
            return false;
        }

        if (duration > long.MaxValue)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NotRepresentable);
        }

        if (computed > DateTime.MaxValue.Ticks)
        {
            throw new GraphJourneyException(GraphJourneyFailureReason.ArrivalNotRepresentable);
        }

        arrival = (long)computed;

        return Contains(targetWindow.Known, arrival);
    }

    private static bool Contains(
        GraphTickRange coverage,
        long instant
    )
        => instant >= coverage.StartInclusive && instant < coverage.EndExclusive;
}
