namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates ordinary bulk execution from requested correlated-reference publication.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The node key.</typeparam>
/// <typeparam name="TEdgeKey">The edge key.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation.</typeparam>
[PublicAPI]
public sealed class GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>
    : GraphBulkMutation<GraphCreateBatchReceipt>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private readonly Func<GraphSupport> _inspectReferences;

    private readonly Func<Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
        CancellationToken, Task>, CancellationToken, Task<GraphCreateBatchReceipt>> _references;

    internal GraphCreatedEdgesOperation(
        Func<CancellationToken, Task<GraphCreateBatchReceipt>> execute,
        Func<GraphSupport> inspect,
        Func<Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task>, CancellationToken, Task<GraphCreateBatchReceipt>> references,
        Func<GraphSupport> inspectReferences
    ) : base(execute, inspect)
    {
        _references = references;
        _inspectReferences = inspectReferences;
    }

    /// <summary>Inspects exact generated-reference publication separately from ordinary execution.</summary>
    /// <returns>The complete correlation and native generation qualification.</returns>
    public GraphSupport InspectReferencesSupport() => _inspectReferences();

    /// <summary>Executes creation and hands exact correlated references to an awaited work-scope callback.</summary>
    /// <param name="consume">Consumes borrowed references before their handing scope ends.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The exact number of created originals.</returns>
    public Task<GraphCreateBatchReceipt> ExecuteWithReferencesAsync(
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(consume);

        return _references(consume, cancellationToken);
    }
}
