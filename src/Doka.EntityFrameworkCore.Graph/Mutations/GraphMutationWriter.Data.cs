namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> : GraphDataMutation<TData>
{
    /// <summary>Replaces supplied mapped data while preserving this edge's structural identity.</summary>
    /// <param name="values">The explicitly supplied mapped data.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual changed or unchanged outcome.</returns>
    public override Task<GraphChangeReceipt> ReplaceAsync(
        TData values,
        CancellationToken cancellationToken
    ) => _edge
        .Binding
        .ResolveExecutor()
        .ExecuteDataChangeAsync(
            new GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
                _edge.CreateRemoveRequest(),
                _mapping,
                values,
                null),
            cancellationToken);

    /// <summary>Updates only selected mapped input fields.</summary>
    /// <param name="changes">An immutable typed field assignment callback, evaluated once per attempt.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual changed or unchanged outcome.</returns>
    public override Task<GraphChangeReceipt> UpdateAsync(
        Func<GraphDataChanges<TData>, GraphDataChanges<TData>> changes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(changes);

        return _edge
            .Binding
            .ResolveExecutor()
            .ExecuteDataChangeAsync(
                new GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
                    _edge.CreateRemoveRequest(),
                    _mapping,
                    default!,
                    changes),
                cancellationToken);
    }

    /// <summary>Inspects mapped data mutation prerequisites without evaluating input callbacks.</summary>
    /// <param name="operation">The selected typed data terminal.</param>
    /// <returns>The common and native qualifications for this mapped role.</returns>
    public override GraphSupport InspectSupport(
        GraphDataMutationOperation operation
    )
    {
        if (operation is not (GraphDataMutationOperation.Replace or GraphDataMutationOperation.Update))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        return GraphQueryQualification.Combine(
            _edge.InspectReferenceOperand(),
            GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                GraphEdgeMutationOperation.Ensure,
                _mapping.Name,
                typeof(TData)));
    }
}
