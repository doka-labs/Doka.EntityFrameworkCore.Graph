namespace Doka.EntityFrameworkCore.Graph;

internal interface IGraphPrivateProofInitializationExecutor
{
    GraphSupport InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphPrivateProofInitializationReceipt<TGraphKey>> InitializePrivateProofsAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
