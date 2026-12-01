namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains an explicitly selected typed data role for one addressed node.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <typeparam name="TData">The declared typed input shape.</typeparam>
public sealed partial class GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> : GraphDataMutation<TData>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphData<TData> _mapping;
    private readonly GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey> _node;

    internal GraphNodeDataMutation(
        GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey> node,
        GraphData<TData> mapping
    )
    {
        _node = node;
        _mapping = mapping;
    }

    /// <summary>Ensures the node and the supplied data claim without replacing existing data.</summary>
    /// <param name="values">Explicitly supplied values; nullable null and defaults are retained.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual added or matching already-present node.</returns>
    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureAsync(
        TData values,
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.NodeLifecycle,
        _node.Binding.Descriptor.ProviderName,
        (Executor: _node.Executor(cancellationToken), Request: _node.Request(GraphNodeMutationOperation.Ensure),
            Mapping: _mapping, Values: values),
        static (state, operationCancellationToken) =>
            state.Executor.EnsureNodeAsync(state.Request, state.Mapping, state.Values, operationCancellationToken),
        null,
        cancellationToken);

    /// <summary>Inspects the typed node route without evaluating values or opening a native scope.</summary>
    /// <param name="operation">The exact addressed node operation.</param>
    /// <returns>The native route's complete typed qualification.</returns>
    public GraphSupport InspectSupport(
        GraphNodeMutationOperation operation
    )
    {
        if (operation is GraphNodeMutationOperation.ReadVersion)
        {
            return _node.InspectSupport(operation);
        }

        var reference = _node.InspectReferenceOperand();
        var support = _node
            .Executor(CancellationToken.None)
            .InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(
                _node.Binding,
                operation,
                _mapping.Name,
                typeof(TData));

        return GraphQueryQualification.Combine(support, reference);
    }
}
