namespace Doka.Graph.Tests;

/// <summary>Declares complete original facts independently of the journey solver's semantic decisions.</summary>
internal readonly record struct JourneyTestEdge<TNodeKey>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    TimeSpan? ConstantDuration = null,
    IGraphDurationContributionSource? DurationSource = null,
    IGraphJourneyAvailabilitySource? Availability = null,
    GraphEdgeAvailabilityRule? AvailabilityRule = null,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull;
