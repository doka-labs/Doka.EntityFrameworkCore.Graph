namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
