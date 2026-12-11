namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Supplies native after-image verification and ordered publication without owning Host persistence.</summary>
internal interface IGraphHostAdjacencyPublication
{
    /// <summary>Verifies persisted Host outputs before any shared publication phase runs.</summary>
    ValueTask CaptureAfterAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Publishes the adapter's contribution to one shared principal/dependent phase.</summary>
    ValueTask PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    );

    /// <summary>Completes selected auxiliary maintenance and final graph revision accounting.</summary>
    ValueTask CompleteAfterAsync(
        CancellationToken cancellationToken
    );
}
