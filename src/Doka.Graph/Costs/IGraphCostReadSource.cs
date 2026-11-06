namespace Doka.Graph;

/// <summary>Reads native typed weights without per-edge lookups or removing missing-weight structural edges.</summary>
internal interface IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
    : IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Proves complete nonnegative effective costs before a nonnegative solver may finish early.</summary>
    /// <remarks>
    /// Consume a qualified same-view integrity/writer proof or execute complete bounded validation under
    /// this scope. Checking only edges that Dijkstra happens to read does not establish this contract.
    /// Signed queries instead validate their source-reachable target-relevant encountered cost rows.
    /// </remarks>
    ValueTask EnsureCostContractAsync(
        TNodeKey source,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphCostQualification qualification,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    /// <summary>Opens joined cost/admission projections after the consumer reserves cursor administration.</summary>
    ValueTask<IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost>> OpenCostEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}

/// <summary>Retains qualification cleanup provenance even when validation fails before search state exists.</summary>
internal sealed class GraphCostQualification
{
    /// <summary>Gets whether an actual qualification owner failed during disposal.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <summary>Closes a concrete validation owner without wrapping a single original exception.</summary>
    internal async ValueTask<Exception?> CloseAsync(
        IAsyncDisposable? owner,
        Exception? primary
    )
    {
        var failure = await GraphReadCleanup
            .CaptureAsync(owner, primary)
            .ConfigureAwait(false);

        CleanupFailed |= !ReferenceEquals(failure, primary);

        return failure;
    }
}
