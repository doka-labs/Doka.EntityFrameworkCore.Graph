namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one exclusively owned physical adjacency table.</summary>
internal sealed record GraphAdjacencyTableDescriptor(
    GraphAdjacencyTableRole Role,
    string EntityName,
    string TableName,
    string? Schema
);
