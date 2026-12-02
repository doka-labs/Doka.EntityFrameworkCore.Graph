namespace Doka.Graph.Tests;

/// <summary>Describes original test relation facts independently of the traversal implementation.</summary>
internal readonly record struct TestEdge<TNodeKey>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull;
