namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares qualification between support inspection and the consumed native execution seam.</summary>
internal abstract partial class GraphQueryExecutor
{
    public abstract string ProviderName { get; }

    /// <summary>Qualifies the same complete request that a terminal rechecks before native execution.</summary>
    public GraphSupport Qualify<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var common = GraphQueryQualification.Inspect(request);
        var native = QualifyCore(request);

        return GraphQueryQualification.Combine(common, native);
    }

    public Task<bool> ContainsNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        Prepare(request, GraphStructuralOperation.ContainsNode, false, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.ContainsNode,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ContainsNodeCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    public Task<bool> ReachabilityAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        Prepare(request, GraphStructuralOperation.Reachability, false, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Reachability,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ReachabilityCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    public Task<GraphReachabilityExploration> ExploreReachabilityAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        Prepare(request, GraphStructuralOperation.Reachability, true, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Reachability,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExploreReachabilityCoreAsync(state.Request, operationCancellationToken),
            static result => result.StopReason,
            cancellationToken);
    }

    public Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> FindPathAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PreparePath(request, false, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.FindPathCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    public Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExplorePathAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PreparePath(request, true, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExplorePathCoreAsync(state.Request, operationCancellationToken),
            static result => result.StopReason,
            cancellationToken);
    }

    /// <summary>Inspects native route prerequisites with no connection, row read or workset creation.</summary>
    protected abstract GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<bool> ContainsNodeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<bool> ReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<GraphReachabilityExploration> ExploreReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>>
        FindPathCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>>
        ExplorePathCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    private void Prepare<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphStructuralOperation operation,
        bool exploratory,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Operation != operation
            || request.Exploratory != exploratory)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The structural request does not match its selected terminal.");
        }

        GraphQueryQualification.EnsureExecutable(Qualify(request));
    }

    private void PreparePath<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        bool exploratory,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (request.Operation is not (GraphStructuralOperation.FindPath or GraphStructuralOperation.ShortestPath))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A path terminal requires an admissible or minimum-edge path request.");
        }

        Prepare(request, request.Operation, exploratory, cancellationToken);
    }
}
