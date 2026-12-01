namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries allocated references without mutating an asynchronous value-type adapter.</summary>
internal readonly record struct GraphAdjacencyOriginalReferences(
    ulong? Original,
    ulong? FromNode,
    ulong? ToNode
);
