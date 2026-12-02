namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies mapped row operations without deciding reference or contribution policy.</summary>
internal interface IGraphAdjacencyPublicationRows
{
    bool IsMultigraph { get; }
    int OrientationCount { get; }

    bool HasRole(
        GraphAdjacencyTableRole role
    );

    ValueTask<ulong> ResolveReferenceAsync(
        GraphAdjacencyTableRole role,
        int endpoint,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
        GraphAdjacencyOriginalReferences references,
        GraphAdjacencyContributionEvidence published,
        CancellationToken cancellationToken
    );
}
