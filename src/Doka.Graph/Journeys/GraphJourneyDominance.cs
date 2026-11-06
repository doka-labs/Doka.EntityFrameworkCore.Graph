namespace Doka.Graph;

/// <summary>Proves continuation simulation only for the complete current request and source view.</summary>
internal static class GraphJourneyDominance
{
    /// <summary>Proves R2 for an entire rounded-affine family before generating its dominated labels.</summary>
    internal static bool DominatesInterval<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> consumed,
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        in GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> interval,
        GraphJourneyRequest request,
        GraphJourneyReduction reductions,
        GraphExecutionObservations? observations
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if ((reductions & GraphJourneyReduction.R2) == 0)
        {
            return false;
        }

        // WHY: Arrival is ceil(affine departure), and arrival minus total wait is also monotone
        // on this single section. Each R2 inequality and continuous visit coverage is therefore
        // proved for the entire family by its endpoints. Mixing R1/R4 endpoint proofs is unsound.
        return DominatesEndpoint(in consumed, in parent, in interval, interval.Range.First, request, observations)
            && DominatesEndpoint(in consumed, in parent, in interval, interval.Range.Last, request, observations);
    }

    private static bool DominatesEndpoint<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> consumed,
        in GraphJourneyWitness<TNodeKey, TEdgeKey> parent,
        in GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> interval,
        long departure,
        GraphJourneyRequest request,
        GraphExecutionObservations? observations
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var arrival = departure
            + GraphDurationArithmetic.EvaluateTicks(
                interval.Duration.Function,
                departure,
                interval.Duration.OriginShift);

        if (arrival < DateTime.MinValue.Ticks
            || arrival > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        var first = parent.IsInitial
            ? departure
            : parent.FirstDeparture;

        var waiting = parent.TotalWait
            + (parent.IsInitial
                ? 0
                : departure - parent.Arrival);

        var known = consumed.VisitCoverage;
        observations?.RecordWork(GraphObservationMetric.DominanceComparisons);

        // WHY: This is a comparison over a proved interval, not a newly examined edge transition.
        // Reuse R2's actual wait-budget, first-departure, visit-limit and hop conditions unchanged.
        return Dominates(
            in consumed,
            (long)arrival,
            first,
            waiting,
            consumed.Hops,
            request,
            GraphJourneyReduction.R2,
            false,
            arrival >= known.StartInclusive && arrival < known.EndExclusive);
    }

    internal static bool Dominates<TNodeKey, TEdgeKey>(
        in GraphJourneyWitness<TNodeKey, TEdgeKey> left,
        long arrival,
        long first,
        long waiting,
        long hops,
        GraphJourneyRequest request,
        GraphJourneyReduction reductions,
        bool translation,
        bool sameWindow
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var waitFits = request.MaximumTotalWait is null || left.TotalWait <= waiting;
        var fastest = request.Objective is GraphJourneyObjective.Fastest;
        var firstFits = !fastest || left.FirstDeparture >= first;
        var hopsFit = left.Hops <= hops;

        if ((reductions & GraphJourneyReduction.R1) != 0
            && left.Arrival == arrival
            && waitFits
            && firstFits
            && hopsFit)
        {
            return true;
        }

        if ((reductions & GraphJourneyReduction.R2) != 0
            && left.Arrival <= arrival
            && request.WaitMode is GraphJourneyWaitMode.Allowed
            && request.MaximumWaitPerVisit is null
            && left.Node.MaximumStay is null
            && sameWindow
            && hopsFit
            && firstFits
            && (request.MaximumTotalWait is null
                || (BigInteger)left.TotalWait + arrival - left.Arrival <= waiting))
        {
            return true;
        }

        if ((reductions & GraphJourneyReduction.R4) == 0
            || !translation
            || left.Arrival > arrival
            || !waitFits)
        {
            return false;
        }

        if (!fastest)
        {
            return left.Arrival < arrival || hopsFit;
        }

        var elapsed = left.Arrival - left.FirstDeparture;
        var otherElapsed = arrival - first;

        return elapsed < otherElapsed || (elapsed == otherElapsed && hopsFit);
    }
}
