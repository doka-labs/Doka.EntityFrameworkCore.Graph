namespace Doka.Graph;

/// <summary>Retains one proved departure family, not its future reachable labels.</summary>
internal readonly record struct GraphJourneyDepartureInterval<TNodeKey, TEdgeKey>(
    GraphJourneyTickInterval Range,
    GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> Edge,
    GraphDurationContribution Duration,
    GraphJourneyWindowEvidence SourceWindow,
    GraphJourneyWindowEvidence EdgeWindow,
    GraphJourneyWindowEvidence TargetWindow
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
