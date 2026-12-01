namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Records one owner and the complete set of distinct expected orientations.</summary>
internal readonly record struct GraphAdjacencyContributionEvidence(
    bool Owner,
    int Count,
    uint Orientations
);
