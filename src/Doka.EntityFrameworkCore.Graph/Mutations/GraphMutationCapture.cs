namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes explicitly requested group effects without opening a native operation.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
[PublicAPI]
public sealed class GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? _delta;
    private readonly bool _direct;
    private readonly GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> _writer;

    internal GraphMutationCapture(
        GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct
    )
    {
        _writer = writer;
        _delta = delta;
        _direct = direct;
        delta?.RequireBinding(writer.Binding);
    }

    /// <summary>Adds an exact relation request while preserving direct-effect selection.</summary>
    /// <param name="request">The bound reachability request.</param>
    /// <returns>A new immutable capture.</returns>
    public GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey> WithReachabilityDelta(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return new GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey>(_writer, request, _direct);
    }

    /// <summary>Adds direct-effect capture without requesting additional reachability work.</summary>
    /// <returns>A new immutable capture.</returns>
    public GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey> WithDirectChanges() => new(_writer, _delta, true);

    /// <summary>Executes work and hands requested results to one awaited callback before completion.</summary>
    /// <param name="work">The serialized child operations.</param>
    /// <param name="consume">Consumes borrowed effects; owned result copies may survive.</param>
    /// <param name="cancellationToken">Cancels forward work.</param>
    /// <returns>The completed group receipt.</returns>
    public Task<GraphGroupReceipt> ExecuteAsync(
        [InstantHandle(RequireAwait = true)]
        Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> work,
        [InstantHandle(RequireAwait = true)]
        Func<GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(consume);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Group,
            _writer.Binding.Descriptor.ProviderName,
            (Writer: _writer, Work: work, Consume: consume, Delta: _delta, Direct: _direct),
            static (state, operationCancellationToken) => state
                .Writer
                .Binding
                .ResolveExecutor()
                .ExecuteGroupAsync(
                    state.Writer,
                    state.Work,
                    state.Consume,
                    state.Delta,
                    state.Direct,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Inspects the complete requested mutation combination without executing callbacks.</summary>
    /// <returns>Native and common prerequisites.</returns>
    public GraphSupport InspectSupport() => _writer.Binding.FindExecutor() is { } executor
        ? executor.InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(_writer.Binding, _delta, _direct)
        : new GraphSupport(GraphSupportStatus.Unsupported, [new GraphSupportRequirement("MutationExecutorRequired")]);
}
