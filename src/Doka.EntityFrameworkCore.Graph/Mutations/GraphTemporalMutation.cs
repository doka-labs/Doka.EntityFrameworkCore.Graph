namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects one atomic operation on an owner's availability contributions.</summary>
[PublicAPI]
public enum GraphAvailabilityMutationOperation
{
    /// <summary>Replaces graph-controlled availability and explicitly clears recurrence contributions.</summary>
    Replace,

    /// <summary>Adds availability without changing existing recurrence contributions.</summary>
    Extend,

    /// <summary>Withdraws coverage while retaining the owning node or edge.</summary>
    Withdraw,
}

public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Gets an immutable writer for this edge's availability.</summary>
    public GraphAvailabilityMutation<TGraphKey, TNodeKey, TEdgeKey> Availability => new(this, null);

    /// <summary>Selects the named duration authority for atomic replacement.</summary>
    /// <param name="mapping">The declared duration role.</param>
    /// <returns>An immutable addressed duration writer.</returns>
    public GraphEdgeDurationMutation<TGraphKey, TNodeKey, TEdgeKey> WithDurations(
        GraphDurations mapping
    )
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ValidateOperand();

        return new GraphEdgeDurationMutation<TGraphKey, TNodeKey, TEdgeKey>(this, mapping);
    }
}

public sealed partial class GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Gets an immutable writer for this node's availability.</summary>
    public GraphAvailabilityMutation<TGraphKey, TNodeKey, TEdgeKey> Availability => new(null, this);
}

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

/// <summary>Replaces one explicitly selected edge duration authority under the ordinary atomic boundary.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge key.</typeparam>
[PublicAPI]
public sealed class GraphEdgeDurationMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> _edge;
    private readonly GraphDurations _mapping;

    internal GraphEdgeDurationMutation(
        GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> edge,
        GraphDurations mapping
    )
    {
        _edge = edge;
        _mapping = mapping;
    }

    /// <summary>Replaces an explicitly writable per-edge constant duration.</summary>
    /// <param name="duration">The supplied nonnegative exact duration.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> ReplaceAsync(
        TimeSpan duration,
        CancellationToken cancellationToken
    ) => ExecuteAsync(null, duration, cancellationToken);

    /// <summary>Replaces graph-owned piecewise sections with the supplied complete profile.</summary>
    /// <param name="profile">The validated immutable constant or affine profile.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged receipt.</returns>
    public Task<GraphChangeReceipt> ReplaceProfileAsync(
        GraphDurationProfile profile,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(profile);

        return ExecuteAsync(profile, null, cancellationToken);
    }

    /// <summary>Inspects the selected duration's write authority without evaluating current values.</summary>
    /// <returns>The same metadata qualification used at execution.</returns>
    public GraphSupport InspectSupport()
    {
        var support = _edge.Binding.FindExecutor() is IGraphTemporalMutationExecutor executor
            ? executor.InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                false,
                GraphAvailabilityMutationOperation.Replace,
                _mapping.Name)
            : new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("TemporalMutationExecutorRequired")]);

        return GraphQueryQualification.Combine(_edge.InspectReferenceOperand(), support);
    }

    private Task<GraphChangeReceipt> ExecuteAsync(
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var edge = _edge.CreateRemoveRequest();
        GraphQueryQualification.EnsureExecutable(InspectSupport());
        var executor = edge.Binding.ResolveExecutor() as IGraphTemporalMutationExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The registered provider has no temporal mutation executor.");

        var request = new GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey>(
            edge.Binding,
            edge,
            null,
            GraphAvailabilityMutationOperation.Replace,
            null,
            _mapping.Name,
            profile,
            constant);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeTemporal,
            edge.Binding.Descriptor.ProviderName,
            (Executor: executor, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ChangeTemporalAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }
}

internal sealed record GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>? Edge,
    GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>? Node,
    GraphAvailabilityMutationOperation Operation,
    GraphWindowSet? Windows,
    string? DurationName,
    GraphDurationProfile? Profile,
    TimeSpan? Constant
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

internal interface IGraphTemporalMutationExecutor
{
    GraphSupport InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        GraphAvailabilityMutationOperation operation,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphChangeReceipt> ChangeTemporalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
