namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. In-process sources answer from loaded state without
// suspending. With the Doka.Graph members as Task, CoreWeightedBenchmarks allocated 9 % to 52 % more per operation over
// 288 cases (at least 28,008 B) at unchanged time.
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
