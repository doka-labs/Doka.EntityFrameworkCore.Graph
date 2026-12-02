namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries actual per-row effects together with exact tuple evidence from its native boundary.</summary>
internal readonly record struct GraphAdjacencyPublishedRow(
    int Inserted,
    GraphAdjacencyEffectProof Proof
);
