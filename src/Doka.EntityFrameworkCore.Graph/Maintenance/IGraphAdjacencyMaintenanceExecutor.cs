namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the actual native mutation registration with the separate maintenance responsibilities.</summary>
internal interface IGraphAdjacencyMaintenanceExecutor
{
    GraphSupport InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
