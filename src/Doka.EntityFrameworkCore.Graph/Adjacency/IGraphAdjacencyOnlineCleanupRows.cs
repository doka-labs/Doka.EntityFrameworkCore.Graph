namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies bounded physical deletions while preserving native set-based statements.</summary>
internal interface IGraphAdjacencyOnlineCleanupRows
{
    bool HasRole(
        GraphAdjacencyTableRole role
    );

    ValueTask<long> DeleteRetiredRoleAsync(
        GraphAdjacencyTableRole role,
        int maximum,
        CancellationToken cancellationToken
    );
}
