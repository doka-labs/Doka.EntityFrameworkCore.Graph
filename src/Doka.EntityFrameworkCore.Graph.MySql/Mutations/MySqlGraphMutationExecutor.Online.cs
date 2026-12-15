namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphOnlineRebuildExecutor
{
    /// <inheritdoc />
    internal override IsolationLevel RequiredIsolation => IsolationLevel.RepeatableRead;

    /// <inheritdoc />
    public IsolationLevel OnlineRebuildIsolation => RequiredIsolation;

    /// <inheritdoc />
    public GraphSupport InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        GraphMaintenanceOperation.PlanOnlineRebuild);

    /// <inheritdoc />
    public Task<GraphOnlineRebuildObservation> ObserveOnlineRebuildAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation? operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => MySqlGraphAdjacencyRebuild.ObserveOnlineAsync(
        binding,
        operation,
        cancellationToken);

    /// <inheritdoc />
    public Task<GraphOnlineRebuildObservation> ExecuteOnlineRebuildPhaseAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.ExecuteOnlineAsync<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        operation,
        phase,
        cancellationToken);
}
