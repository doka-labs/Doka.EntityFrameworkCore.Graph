namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects an explicit instance lifecycle operation for metadata inspection.</summary>
[PublicAPI]
public enum GraphInstanceMutationOperation
{
    /// <summary>Reads declared version and incarnation proof without ending or clearing the instance.</summary>
    ReadVersion,

    /// <summary>Removes logical edges while preserving nodes and the instance.</summary>
    ClearEdges,

    /// <summary>Ends a graph-owned instance and its declared graph consequences.</summary>
    End,

    /// <summary>Coordinates the actual Host lifecycle callback and verifies instance end.</summary>
    EndUsingHost,
}

/// <summary>Separates relationship clearing from explicit graph-instance end.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed partial class GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphInstanceMutation(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        Binding = binding;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Atomically removes current originals while retaining every node and the instance.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The number of actual logical originals removed.</returns>
    public Task<GraphRemoveBatchReceipt> ClearEdgesAsync(
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.InstanceLifecycle,
        Binding.Descriptor.ProviderName,
        (Executor: Executor(cancellationToken), Request: Request(GraphInstanceMutationOperation.ClearEdges)),
        static (state, operationCancellationToken) =>
            state.Executor.ClearEdgesAsync(state.Request, operationCancellationToken),
        null,
        cancellationToken);

    /// <summary>Explicitly ends an instance whose mapped lifecycle is owned by the graph.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The complete ended instance identity.</returns>
    public Task<GraphInstanceEndReceipt<TGraphKey>> EndAsync(
        CancellationToken cancellationToken
    ) => ExecuteEndAsync(GraphInstanceMutationOperation.End, null, cancellationToken);

    /// <summary>Coordinates explicit Host instance end without implicitly deleting unknown Host resources.</summary>
    /// <param name="hostChange">The awaited Host callback, which explicitly performs any required save.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual ended instance identity.</returns>
    public Task<GraphInstanceEndReceipt<TGraphKey>> EndUsingHostAsync(
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(hostChange);

        return ExecuteEndAsync(GraphInstanceMutationOperation.EndUsingHost, hostChange, cancellationToken);
    }

    /// <summary>Inspects metadata without opening a scope or invoking the Host callback.</summary>
    /// <param name="operation">The exact instance operation.</param>
    /// <returns>The actual native route's qualification.</returns>
    public GraphSupport InspectSupport(
        GraphInstanceMutationOperation operation
    ) => operation is GraphInstanceMutationOperation.ReadVersion
        ? GraphVersionOperations.Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, GraphVersionRole.Instance)
        : Executor(CancellationToken.None)
            .InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation);

    private Task<GraphInstanceEndReceipt<TGraphKey>> ExecuteEndAsync(
        GraphInstanceMutationOperation operation,
        Func<CancellationToken, Task>? hostChange,
        CancellationToken cancellationToken
    )
    {
        var executor = Executor(cancellationToken);
        var request = Request(operation, hostChange);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.InstanceLifecycle,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.EndInstanceAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    private GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> Request(
        GraphInstanceMutationOperation operation,
        Func<CancellationToken, Task>? hostChange = null
    )
    {
        Binding.HostBinding.ValidateReferenceAddress();

        return new GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation, hostChange);
    }

    private IGraphLifecycleExecutor Executor(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.Validate();

        return Binding.ResolveExecutor() as IGraphLifecycleExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The registered native executor does not provide instance lifecycle operations.");
    }
}
