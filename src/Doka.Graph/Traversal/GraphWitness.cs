namespace Doka.Graph;

/// <summary>Stores a stable predecessor link and the original oriented edge used to discover its node.</summary>
internal readonly record struct GraphWitness<TNodeKey, TEdgeKey>(
    TNodeKey NodeKey,
    int ParentIndex,
    TEdgeKey EdgeKey,
    EdgeKind Kind,
    bool IsReversed
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
