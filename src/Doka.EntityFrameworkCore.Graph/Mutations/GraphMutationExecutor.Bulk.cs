namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal Task<GraphAddBatchReceipt> ExecuteBulkAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>, CancellationToken, Task>?
            consume,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Binding.HostBinding.ValidateReferenceAddress();
        GraphQueryQualification.EnsureExecutable(InspectBulk(request, consume is not null));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Bulk,
            ProviderName,
            (Executor: this, Request: request, Consume: consume),
            static (state, operationCancellationToken) => state.Executor.ExecuteBulkCoreAsync(
                state.Request,
                state.Consume,
                operationCancellationToken),
            null,
            cancellationToken);
    }

    internal GraphSupport InspectBulk<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull => GraphQueryQualification.Combine(
        Qualify<TGraphKey, TNodeKey, TEdgeKey>(
            request.Binding,
            GraphEdgeMutationOperation.Ensure,
            request.Mapping?.Name,
            request.Mapping is null
                ? null
                : typeof(TData)),
        InspectBulkCore(request, references));

    protected abstract GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull;

    protected abstract Task<GraphAddBatchReceipt> ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
        TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>, CancellationToken, Task>?
            consume,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull;
}
