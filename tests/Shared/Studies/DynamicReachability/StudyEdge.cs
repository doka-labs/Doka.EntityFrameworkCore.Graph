namespace Doka.Graph.Studies;

/// <summary>Distinguishes an edge's storage identity from its endpoint pair.</summary>
internal readonly record struct StudyEdge(
    long Id,
    long From,
    long To
);
