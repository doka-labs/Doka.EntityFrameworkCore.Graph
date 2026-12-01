namespace Doka.EntityFrameworkCore.Graph;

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
