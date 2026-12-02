namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates one current native phase from the shared Host callback/commit protocol.</summary>
internal interface IGraphOnlineRebuildExecutor
{
    IsolationLevel OnlineRebuildIsolation { get; }

    GraphSupport InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Reads committed ownership outside a phase transaction, without mutating or repairing state.</summary>
    Task<GraphOnlineRebuildObservation> ObserveOnlineRebuildAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation? operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull;

    /// <summary>Executes one bounded phase under the supplied original Host transaction.</summary>
    Task<GraphOnlineRebuildObservation> ExecuteOnlineRebuildPhaseAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
