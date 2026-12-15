namespace Doka.Graph.Testing;

/// <summary>Holds one reported reachability delta with the cyclic connection relation before and after its group.</summary>
/// <param name="Added">The pairs the delta reports as added.</param>
/// <param name="Removed">The pairs the delta reports as removed.</param>
/// <param name="Direct">The direct edge changes as kind, edge key, source and target.</param>
/// <param name="Before">The cyclic connection pairs before the group.</param>
/// <param name="After">The cyclic connection pairs after the group.</param>
internal sealed record GraphCyclicDeltaObservation(
    IReadOnlyList<(long Source, long Target)> Added,
    IReadOnlyList<(long Source, long Target)> Removed,
    IReadOnlyList<(GraphDirectEdgeChangeKind Kind, long Edge, long Source, long Target)> Direct,
    IReadOnlyList<(long Source, long Target)> Before,
    IReadOnlyList<(long Source, long Target)> After
);
