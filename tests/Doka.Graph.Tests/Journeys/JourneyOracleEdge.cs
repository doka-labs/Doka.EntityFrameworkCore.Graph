namespace Doka.Graph.Tests;

/// <summary>Declares one original edge; availability is a finite part of the actual test data.</summary>
internal sealed record JourneyOracleEdge(
    int Key,
    string Source,
    string Target,
    IReadOnlyList<JourneyOracleWindow> Availability,
    IReadOnlyList<JourneyOracleSection> Sections,
    EdgeKind Kind = EdgeKind.Directed,
    GraphEdgeAvailabilityRule? AvailabilityRule = null,
    bool IsAdmitted = true
);
