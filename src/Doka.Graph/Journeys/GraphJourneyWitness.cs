namespace Doka.Graph;

/// <summary>Retains one immutable timed prefix; arena parent aliases own its history.</summary>
internal readonly record struct GraphJourneyWitness<TNodeKey, TEdgeKey>(
    GraphJourneyNodeFacts<TNodeKey> Node,
    long Arrival,
    long FirstDeparture,
    long TotalWait,
    long Hops,
    TEdgeKey Edge,
    EdgeKind Kind,
    bool IsReversed,
    long Departure,
    bool IsInitial,
    GraphTickRange VisitCoverage
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
