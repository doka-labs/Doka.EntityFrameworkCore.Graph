namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteCreateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PrepareCreate(request, null, null, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeCreate,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteCreateCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PrepareCreate(request, mapping.Name, typeof(TData), cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeCreate,
            ProviderName,
            (Executor: this, Request: request, Mapping: mapping, Values: values),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteCreateCoreAsync(
                    state.Request,
                    state.Mapping,
                    state.Values,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    private static void PrepareCreate<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        string? dataName,
        Type? dataType,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Binding.HostBinding.ValidateReferenceAddress();
        _ = request.Binding.ResolveKind(request.Structure);
        GraphQueryQualification.EnsureExecutable(
            InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                dataName,
                dataType));

        if (!request.Binding.Descriptor.IsMultigraph)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Independent generated creation requires a multigraph mapping.");
        }
    }

    protected abstract Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
