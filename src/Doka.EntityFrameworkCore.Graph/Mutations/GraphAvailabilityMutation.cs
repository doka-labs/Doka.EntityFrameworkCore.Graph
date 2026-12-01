namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Changes availability without deleting the owner or replacing unrelated Host data.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge key.</typeparam>
[PublicAPI]
public sealed class GraphAvailabilityMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>? _edge;
    private readonly GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>? _node;

    internal GraphAvailabilityMutation(
        GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>? edge,
        GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>? node
    )
    {
        _edge = edge;
        _node = node;
    }

    /// <summary>Replaces graph-controlled coverage, retaining the owner when the input is empty.</summary>
    /// <param name="windows">The complete finite or unbounded replacement set.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> ReplaceAsync(
        GraphWindowSet windows,
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphAvailabilityMutationOperation.Replace, windows, cancellationToken);

    /// <summary>Adds coverage to graph-controlled windows while preserving recurrence contributions.</summary>
    /// <param name="windows">The coverage to add.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> ExtendAsync(
        GraphWindowSet windows,
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphAvailabilityMutationOperation.Extend, windows, cancellationToken);

    /// <summary>Subtracts coverage, splitting representable windows without removing the owner.</summary>
    /// <param name="windows">The coverage to withdraw.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> WithdrawAsync(
        GraphWindowSet windows,
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphAvailabilityMutationOperation.Withdraw, windows, cancellationToken);

    /// <summary>Inspects mapped storage and ownership without reading rows or opening a transaction.</summary>
    /// <param name="operation">The requested availability operation.</param>
    /// <returns>The actual registered route's qualification.</returns>
    public GraphSupport InspectSupport(
        GraphAvailabilityMutationOperation operation
    )
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var binding = _edge?.Binding ?? _node!.Binding;
        var reference = _edge?.InspectReferenceOperand() ?? _node!.InspectReferenceOperand();
        var support = binding.FindExecutor() is IGraphTemporalMutationExecutor executor
            ? executor.InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                _node is not null,
                operation,
                null)
            : Missing();

        return GraphQueryQualification.Combine(reference, support);
    }

    private Task<GraphChangeReceipt> ExecuteAsync(
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet windows,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(windows);
        var edge = _edge?.CreateRemoveRequest();
        var node = _node?.Request(GraphNodeMutationOperation.Ensure);
        var binding = edge?.Binding ?? node!.Binding;
        var executor = binding.ResolveExecutor() as IGraphTemporalMutationExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The registered provider has no temporal mutation executor.");

        GraphQueryQualification.EnsureExecutable(InspectSupport(operation));

        var request = new GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            edge,
            node,
            operation,
            windows,
            null,
            null,
            null);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeTemporal,
            binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ChangeTemporalAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    private static GraphSupport Missing() => new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("TemporalMutationExecutorRequired")]);
}
