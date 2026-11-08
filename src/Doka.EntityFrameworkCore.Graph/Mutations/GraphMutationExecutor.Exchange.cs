namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PrepareExchange(request, null, null, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeExchange,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteExchangeCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PrepareExchange(request, mapping.Name, typeof(TData), cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeExchange,
            ProviderName,
            (Executor: this, Request: request, Mapping: mapping, Values: values),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteExchangeCoreAsync(
                    state.Request,
                    state.Mapping,
                    state.Values,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    private void PrepareExchange<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        string? dataName,
        Type? dataType,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Previous.Binding.HostBinding.ValidateReferenceAddress();
        request.Previous.Binding.RequireCompatible(request.Previous.ReferenceOperand);
        _ = request.Previous.Binding.ResolveKind(request.Structure);
        GraphQueryQualification.EnsureExecutable(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(
                request.Previous.Binding,
                GraphEdgeMutationOperation.Ensure,
                dataName,
                dataType));
    }

    protected abstract Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    protected abstract Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
