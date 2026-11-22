namespace Doka.EntityFrameworkCore.Graph;

[PublicAPI]
public sealed partial class GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Replaces supplied mapped node values while preserving omitted optional assignments.</summary>
    /// <param name="values">The explicitly supplied typed mapped values.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>Whether actual persisted values changed.</returns>
    public override Task<GraphChangeReceipt> ReplaceAsync(
        TData values,
        CancellationToken cancellationToken
    ) => ExecuteDataAsync(values, null, cancellationToken);

    /// <summary>Updates only explicitly selected fields of the declared node data role.</summary>
    /// <param name="changes">Builds immutable typed field assignments within the actual mutation attempt.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>Whether actual persisted values changed.</returns>
    public override Task<GraphChangeReceipt> UpdateAsync(
        Func<GraphDataChanges<TData>, GraphDataChanges<TData>> changes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(changes);

        return ExecuteDataAsync(default!, changes, cancellationToken);
    }

    private Task<GraphChangeReceipt> ExecuteDataAsync(
        TData values,
        Func<GraphDataChanges<TData>, GraphDataChanges<TData>>? change,
        CancellationToken cancellationToken
    )
    {
        var executor = _node.Executor(cancellationToken);
        var request = new GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
            _node.Request(GraphNodeMutationOperation.Ensure),
            _mapping,
            values,
            change);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.NodeData,
            _node.Binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ChangeNodeDataAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Inspects the selected data operation without evaluating a value getter or change callback.</summary>
    /// <param name="operation">The exact data terminal.</param>
    /// <returns>The actual route's metadata qualification.</returns>
    public override GraphSupport InspectSupport(
        GraphDataMutationOperation operation
    )
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        return InspectSupport(GraphNodeMutationOperation.Ensure);
    }
}
