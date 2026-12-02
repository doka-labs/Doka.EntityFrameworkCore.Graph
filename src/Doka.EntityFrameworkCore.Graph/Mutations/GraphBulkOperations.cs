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
        where TCorrelation : notnull => new(
        cancellationToken => request
            .Binding
            .ResolveExecutor()
            .ExecuteBulkAsync(request, null, cancellationToken),
        () => Inspect(request));

    internal static GraphBulkMutation<GraphCreateBatchReceipt> Create<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
        TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull => new(
        async cancellationToken => new GraphCreateBatchReceipt(
            (await request
                .Binding
                .ResolveExecutor()
                .ExecuteBulkAsync(request, null, cancellationToken)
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
            async cancellationToken => new GraphCreateBatchReceipt(
                (await request
                    .Binding
                    .ResolveExecutor()
                    .ExecuteBulkAsync(request, null, cancellationToken)
                    .ConfigureAwait(false)).Added),
            () => Inspect(request),
            async (consume, cancellationToken) => new GraphCreateBatchReceipt(
                (await request
                    .Binding
                    .ResolveExecutor()
                    .ExecuteBulkAsync(request, consume, cancellationToken)
                    .ConfigureAwait(false)).Added),
            () => Inspect(request, references: true));
    }

    private static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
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
