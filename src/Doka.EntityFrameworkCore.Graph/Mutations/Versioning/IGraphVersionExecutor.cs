namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares one provider registration for role-specific current proofreads.</summary>
internal interface IGraphVersionExecutor
{
    GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    GraphSupport InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphVersionState> ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphSourceKey? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
