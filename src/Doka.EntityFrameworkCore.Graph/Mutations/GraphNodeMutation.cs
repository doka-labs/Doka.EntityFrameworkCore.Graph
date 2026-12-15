namespace Doka.EntityFrameworkCore.Graph;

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
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task> hostChange,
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
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task> hostChange,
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
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task> hostChange,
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
            static (state, operationCancellationToken)
                => state.Executor.EnsureNodeAsync(state.Request, operationCancellationToken),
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
            static (state, operationCancellationToken)
                => state.Executor.RemoveNodeAsync(state.Request, operationCancellationToken),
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
