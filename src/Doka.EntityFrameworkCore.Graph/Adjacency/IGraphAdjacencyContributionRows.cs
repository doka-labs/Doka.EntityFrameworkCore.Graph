namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads mapped physical owner and orientation evidence without choosing completeness policy.</summary>
internal interface IGraphAdjacencyContributionRows
{
    int OrientationCount { get; }

    ValueTask<bool> ReadOwnerAsync(
        GraphAdjacencyOriginalReferences references,
        CancellationToken cancellationToken
    );

    ValueTask<GraphAdjacencyContributionEvidence> ReadOrientationsAsync(
        GraphAdjacencyOriginalReferences references,
        CancellationToken cancellationToken
    );
}
