namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps the native effect count together with its actual absence proof.</summary>
internal readonly record struct GraphAdjacencyDeleteEvidence(
    long Removed,
    GraphAdjacencyEffectProof Proof
);
