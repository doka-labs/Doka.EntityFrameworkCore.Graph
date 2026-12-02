namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports the native scope row effect and its complete fence readback.</summary>
internal readonly record struct GraphAdjacencyFenceEvidence(
    bool Present,
    long Changed,
    GraphAdjacencyEffectProof Proof
);
