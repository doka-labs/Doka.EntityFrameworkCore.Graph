namespace Doka.Graph;

/// <summary>Retains one original arc and its already projected target facts without a neighbor-read loop.</summary>
internal readonly struct GraphJourneyEdgeFacts<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphJourneyEdgeFacts(
        GraphArc<TNodeKey, TEdgeKey> arc,
        GraphJourneyNodeFacts<TNodeKey> target,
        TimeSpan? constantDuration,
        IGraphDurationContributionSource? durationSource = null,
        IGraphJourneyAvailabilitySource? availability = null,
        GraphEdgeAvailabilityRule? availabilityRule = null
    )
    {
        if (availabilityRule is { } selectedRule)
        {
            GraphJourneyValueRules.ValidateAvailabilityRule(selectedRule, nameof(availabilityRule));
        }

        Arc = arc;
        Target = target;
        ConstantDuration = constantDuration;
        DurationSource = durationSource;
        Availability = availability;
        AvailabilityRule = availabilityRule;
    }

    internal GraphArc<TNodeKey, TEdgeKey> Arc { get; }

    internal GraphJourneyNodeFacts<TNodeKey> Target { get; }

    /// <summary>Gets an explicit direct/shared constant; missing is never implicitly zero.</summary>
    internal TimeSpan? ConstantDuration { get; }

    /// <summary>Gets an explicit profile/recurrence source; invalid values retain duration errors.</summary>
    internal IGraphDurationContributionSource? DurationSource { get; }

    internal IGraphJourneyAvailabilitySource? Availability { get; }

    internal GraphEdgeAvailabilityRule? AvailabilityRule { get; }

    /// <summary>Requires the alternative constant and contribution authorities to be mutually exclusive.</summary>
    /// <remarks>
    /// Call only after charging the actual state/edge/direction attempt and establishing applicable availability.
    /// Raw projection does not invoke this check. Equal values do not reconcile two selected authorities.
    /// An absent selection remains raw data; a required departure diagnoses missing duration later.
    /// </remarks>
    internal void ValidateDurationSelection()
    {
        if (ConstantDuration.HasValue
            && DurationSource is not null)
        {
            throw new GraphDurationException(GraphDurationFailureReason.ConflictingSources);
        }
    }
}
