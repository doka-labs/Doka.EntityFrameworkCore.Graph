namespace Doka.Graph;

/// <summary>Preserves a proved departure piece without collapsing different phases into one minimum.</summary>
internal readonly record struct GraphJourneyBoundaryFamily(
    GraphJourneyTickInterval Range,
    GraphDurationContribution Duration,
    BigInteger? ThroughEnd,
    bool RequiresAnotherHop
);
