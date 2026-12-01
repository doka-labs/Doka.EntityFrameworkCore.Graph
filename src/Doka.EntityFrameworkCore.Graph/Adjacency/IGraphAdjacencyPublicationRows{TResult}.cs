namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Returns native IO outcomes without allocating a conversion wrapper for another provider's result
/// type.</summary>
internal interface IGraphAdjacencyPublicationRows<TResult> : IGraphAdjacencyPublicationRows
{
    ValueTask<TResult> InsertOwnerAsync(
        GraphAdjacencyOriginalReferences references,
        CancellationToken cancellationToken
    );

    ValueTask<TResult> InsertOrientationAsync(
        GraphAdjacencyOriginalReferences references,
        int orientation,
        CancellationToken cancellationToken
    );

    GraphAdjacencyPublishedRow ObserveInsertedRow(
        TResult result
    );
}
