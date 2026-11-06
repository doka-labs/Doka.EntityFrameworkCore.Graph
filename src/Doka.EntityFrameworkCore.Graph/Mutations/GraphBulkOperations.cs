namespace Doka.EntityFrameworkCore.Graph;

internal static class GraphBulkOperations
{
    internal static GraphBulkMutation<GraphAddBatchReceipt> Named<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
        TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull =>
        new(
            token => request
                .Binding
                .ResolveExecutor()
                .ExecuteBulkAsync(request, null, token),
            () => Inspect(request));

    internal static GraphBulkMutation<GraphCreateBatchReceipt> Create<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
        TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull =>
        new(
            async token => new GraphCreateBatchReceipt(
                (await request
                    .Binding
                    .ResolveExecutor()
                    .ExecuteBulkAsync(request, null, token)
                    .ConfigureAwait(false)).Added),
            () => Inspect(request));

    internal static GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>
        Created<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        return new GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
            async token => new GraphCreateBatchReceipt(
                (await request
                    .Binding
                    .ResolveExecutor()
                    .ExecuteBulkAsync(request, null, token)
                    .ConfigureAwait(false)).Added),
            () => Inspect(request),
            async (consume, token) => new GraphCreateBatchReceipt(
                (await request
                    .Binding
                    .ResolveExecutor()
                    .ExecuteBulkAsync(request, consume, token)
                    .ConfigureAwait(false)).Added),
            () => Inspect(request, references: true));
    }

    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references = false
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        var executor = request.Binding.FindExecutor();

        return executor is not null
            ? executor.InspectBulk(request, references)
            : GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                GraphEdgeMutationOperation.Ensure,
                request.Mapping?.Name,
                request.Mapping is null
                    ? null
                    : typeof(TData));
    }
}

internal abstract partial class GraphMutationExecutor
{
    internal Task<GraphAddBatchReceipt> ExecuteBulkAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task>? consume,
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
            static (state, operationToken) =>
                state.Executor.ExecuteBulkCoreAsync(state.Request, state.Consume, operationToken),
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
        where TCorrelation : notnull =>
        GraphQueryQualification.Combine(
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

    protected abstract Task<GraphAddBatchReceipt>
        ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                CancellationToken, Task>? consume,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull;
}
