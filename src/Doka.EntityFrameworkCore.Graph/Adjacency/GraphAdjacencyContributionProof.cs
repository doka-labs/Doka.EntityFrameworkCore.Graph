namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Pairs raw relation evidence with its compiler-qualified structural orientation count.</summary>
internal readonly record struct GraphAdjacencyContributionProof(
    int Expected,
    GraphAdjacencyContributionEvidence Evidence
);
