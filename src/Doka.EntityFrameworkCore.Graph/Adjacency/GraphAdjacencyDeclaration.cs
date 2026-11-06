namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects persistent adjacency without retaining its configuration callback or runtime state.</summary>
internal sealed record GraphAdjacencyDeclaration(
    string? TablePrefix,
    string? Schema,
    bool CompactNodes,
    bool CompactOriginals
)
{
    /// <summary>Selects the migration-managed ownership and progress tuple for online rebuilding.</summary>
    internal bool OnlineRebuild { get; init; }
}
