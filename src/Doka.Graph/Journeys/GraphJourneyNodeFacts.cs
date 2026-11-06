namespace Doka.Graph;

/// <summary>Combines shared membership/canonical identity with optional current-visit temporal facts.</summary>
internal readonly struct GraphJourneyNodeFacts<TNodeKey>
    where TNodeKey : notnull
{
    internal GraphJourneyNodeFacts(
        GraphNodeInspection<TNodeKey> inspection,
        IGraphJourneyAvailabilitySource? availability = null,
        TimeSpan? minimumTransfer = null,
        TimeSpan? maximumStay = null
    )
    {
        GraphJourneyValueRules.ValidateOptionalNonnegative(minimumTransfer, nameof(minimumTransfer));
        GraphJourneyValueRules.ValidateOptionalNonnegative(maximumStay, nameof(maximumStay));

        Inspection = inspection;
        Availability = availability;
        MinimumTransfer = minimumTransfer;
        MaximumStay = maximumStay;
    }

    internal GraphNodeInspection<TNodeKey> Inspection { get; }

    /// <summary>Gets the declared source, or null for absent availability meaning truly unbounded.</summary>
    internal IGraphJourneyAvailabilitySource? Availability { get; }

    internal TimeSpan? MinimumTransfer { get; }

    internal TimeSpan? MaximumStay { get; }
}
