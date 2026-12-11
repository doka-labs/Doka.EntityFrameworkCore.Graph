namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. In-process sources answer from loaded state without
// suspending. With the Doka.Graph members as Task, CoreWeightedBenchmarks allocated 9 % to 52 % more per operation over
// 288 cases (at least 28,008 B) at unchanged time.
/// <summary>Reads one qualified graph binding and compatible host read view without owning the host context.</summary>
/// <remarks>
/// Canonical input and neighbor keys share one equality domain. A provider must prove its comparers
/// against native identity; CLR equality is not an implicit substitute for a database collation.
/// Admission facts belong in bounded edge projections, not per-neighbor inspection queries.
/// </remarks>
internal interface IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the graph instance within this operation's bound definition and store.</summary>
    GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the immutable structural rules of this binding.</summary>
    GraphRules Rules { get; }

    /// <summary>Gets qualified equality for canonical complete node keys.</summary>
    IEqualityComparer<TNodeKey> NodeComparer { get; }

    /// <summary>Gets qualified equality for complete original edge identities.</summary>
    IEqualityComparer<TEdgeKey> EdgeComparer { get; }

    /// <summary>Resolves required membership and canonical identity before ordinary negative results.</summary>
    ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    /// <summary>Opens bounded edge reading after the consumer has reserved the cursor administration record.</summary>
    /// <remarks>The returned cursor does not own or dispose the host context or transaction.</remarks>
    ValueTask<IGraphEdgeCursor<TNodeKey, TEdgeKey>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
