namespace Doka.EntityFrameworkCore.Graph;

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
