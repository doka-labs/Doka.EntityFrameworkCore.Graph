namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a node lifecycle operation for metadata-only capability inspection.</summary>
[PublicAPI]
public enum GraphNodeMutationOperation
{
    /// <summary>Reads declared version and incarnation proof without a source mutation.</summary>
    ReadVersion,

    /// <summary>Ensures explicit participation without replacing existing values.</summary>
    Ensure,

    /// <summary>Removes explicit participation only when no incident original remains.</summary>
    Remove,

    /// <summary>Atomically removes explicit participation and its incident originals.</summary>
    Detach,

    /// <summary>Coordinates actual Host addition and verifies the resulting participation.</summary>
    AddUsingHost,

    /// <summary>Coordinates actual Host removal with Restrict semantics.</summary>
    RemoveUsingHost,

    /// <summary>Coordinates actual Host removal with explicit incident-original deletion.</summary>
    DetachUsingHost,
}

/// <summary>Addresses explicit node participation separately from the Host entity lifecycle.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed partial class GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly TNodeKey _key;
    private readonly GraphValue<NodeReference<TGraphKey, TNodeKey>> _referenceOperand;

    internal GraphNodeMutation(
        GraphMutationBinding<TGraphKey> binding,
        TNodeKey key,
        GraphValue<NodeReference<TGraphKey, TNodeKey>> referenceOperand
    )
    {
        Binding = binding;
        _key = key;
        _referenceOperand = referenceOperand;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Ensures explicit participation without changing an existing node's mapped data.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual added or already-present node.</returns>
    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureAsync(
        CancellationToken cancellationToken
    ) => ExecuteEnsureAsync(GraphNodeMutationOperation.Ensure, null, cancellationToken);

    /// <summary>Removes participation only after proving that no incident original remains.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The removed or already-absent node identity.</returns>
    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveAsync(
        CancellationToken cancellationToken
    ) => ExecuteRemoveAsync(GraphNodeMutationOperation.Remove, null, cancellationToken);

    /// <summary>Atomically removes participation and every actual incident original.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The removed or already-absent node identity.</returns>
    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> DetachAsync(
        CancellationToken cancellationToken
    ) => ExecuteRemoveAsync(GraphNodeMutationOperation.Detach, null, cancellationToken);

    /// <summary>Executes the supplied Host change and verifies actual node participation afterward.</summary>
    /// <param name="hostChange">The awaited Host callback, which explicitly performs any required save.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The added or already-present actual node.</returns>
    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> AddUsingHostAsync(
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(hostChange);

        return ExecuteEnsureAsync(GraphNodeMutationOperation.AddUsingHost, hostChange, cancellationToken);
    }

    /// <summary>Coordinates actual Host removal after Restrict has proved no incident original exists.</summary>
    /// <param name="hostChange">The awaited Host callback, which explicitly performs any required save.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual removed or already-absent node.</returns>
    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveUsingHostAsync(
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(hostChange);

        return ExecuteRemoveAsync(GraphNodeMutationOperation.RemoveUsingHost, hostChange, cancellationToken);
    }

    /// <summary>Atomically deletes incident originals and coordinates actual Host removal.</summary>
    /// <param name="hostChange">The awaited Host callback, which explicitly performs any required save.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual removed or already-absent node.</returns>
    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> DetachUsingHostAsync(
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(hostChange);

        return ExecuteRemoveAsync(GraphNodeMutationOperation.DetachUsingHost, hostChange, cancellationToken);
    }

    private Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> ExecuteEnsureAsync(
        GraphNodeMutationOperation operation,
        Func<CancellationToken, Task>? hostChange,
        CancellationToken cancellationToken
    )
    {
        var executor = Executor(cancellationToken);
        var request = Request(operation, hostChange);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.NodeLifecycle,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.EnsureNodeAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    private Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> ExecuteRemoveAsync(
        GraphNodeMutationOperation operation,
        Func<CancellationToken, Task>? hostChange,
        CancellationToken cancellationToken
    )
    {
        var executor = Executor(cancellationToken);
        var request = Request(operation, hostChange);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.NodeLifecycle,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.RemoveNodeAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Selects an existing typed node-data role without evaluating any input getter.</summary>
    /// <typeparam name="TData">The declared typed input shape.</typeparam>
    /// <param name="mapping">The existing named node data role.</param>
    /// <returns>A new immutable typed node description.</returns>
    public GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> WithData<TData>(
        GraphData<TData> mapping
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(mapping);

        return new GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>(this, mapping);
    }

    /// <summary>Inspects metadata without reading rows, evaluating data or invoking the Host callback.</summary>
    /// <param name="operation">The exact node lifecycle operation.</param>
    /// <returns>The actual native route's qualification.</returns>
    public GraphSupport InspectSupport(
        GraphNodeMutationOperation operation
    )
    {
        var reference = InspectReferenceOperand();
        var support = operation is GraphNodeMutationOperation.ReadVersion
            ? GraphVersionOperations.Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, GraphVersionRole.Node)
            : Executor(CancellationToken.None)
                .InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation, null, null);

        return GraphQueryQualification.Combine(support, reference);
    }

    internal GraphSupport InspectReferenceOperand()
    {
        Binding.Validate();

        return Binding.InspectReference(_referenceOperand);
    }

    internal GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> Request(
        GraphNodeMutationOperation operation,
        Func<CancellationToken, Task>? hostChange = null
    )
    {
        Binding.HostBinding.ValidateReferenceAddress();
        Binding.RequireCompatible(_referenceOperand);

        return new GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, _key, operation, hostChange);
    }

    internal IGraphLifecycleExecutor Executor(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.Validate();

        return Binding.ResolveExecutor() as IGraphLifecycleExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The registered native executor does not provide node lifecycle operations.");
    }
}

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
