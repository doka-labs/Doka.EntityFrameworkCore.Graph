namespace Doka.EntityFrameworkCore.Graph;

internal interface IGraphTemporalMutationExecutor
{
    GraphSupport InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        GraphAvailabilityMutationOperation operation,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphChangeReceipt> ChangeTemporalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
