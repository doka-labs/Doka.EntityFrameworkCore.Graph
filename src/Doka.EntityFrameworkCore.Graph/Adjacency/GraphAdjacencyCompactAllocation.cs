namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains allocator correlation separately from a recoverable provider conflict.</summary>
internal readonly record struct GraphAdjacencyCompactAllocation(
    ulong? Expected,
    Exception? Conflict
);
