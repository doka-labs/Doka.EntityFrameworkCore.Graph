namespace Doka.Graph.Tests;

/// <summary>Records independently declared original-edge facts used by weighted fixtures and oracles.</summary>
internal readonly record struct CostTestEdge<TNodeKey, TCost>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    TCost Cost,
    bool HasCost = true,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull
    where TCost : struct;
