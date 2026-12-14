namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphQueryExecutor
{
    /// <summary>Rejects repeated result references on engines that cannot reopen their private result table.</summary>
    internal virtual void RequireRepeatedReferences(
        GraphBinding binding
    ) { }

    internal GraphSupport QualifySet<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        SetQueryOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => GraphQueryQualification.Combine(
        GraphQueryQualification.Inspect(request),
        QualifySetCore(request, operation));

    internal ValueTask<GraphQueryRelation<TResult>> OpenSetAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        context.Execution.Checkpoint(cancellationToken);
        GraphQueryQualification.EnsureExecutable(QualifySet(request, context.Operation));

        return OpenSetCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(request, context, cancellationToken);
    }

    protected virtual GraphSupport QualifySetCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        SetQueryOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("NativeSetExecutorRequired")]);

    protected virtual ValueTask<GraphQueryRelation<TResult>> OpenSetCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The selected provider does not implement native graph result relations.");

    internal virtual GraphQueryRelation<TEntity> SelectNodeEntities<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TEntity : class => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The provider cannot project the explicitly requested mapped node entity type.");

    internal virtual GraphSupport QualifyHost<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("NativeHostCompositionRequired")]);

    internal virtual Task PrepareHostAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The provider cannot prepare the composed Host source in the graph read view.");

    internal virtual Task PrepareResultQueryAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable query,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The provider cannot qualify the final result query in this graph read view.");

    internal virtual GraphQueryRelation<TResult> DescribeSet<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The provider cannot describe this result relation without opening its read view.");
}
