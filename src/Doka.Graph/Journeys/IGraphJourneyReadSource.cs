namespace Doka.Graph;

/// <summary>Optionally extends the canonical binding/view; structural sources need no temporal members.</summary>
internal interface IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets a source-derived closed-definition translation proof covering every node and edge role.</summary>
    /// <remarks>
    /// Unknown/unread source shapes defeat this fact. It is not a caller assertion or duration-value validation.
    /// The proof and every projection belong to this same qualified definition/read view.
    /// </remarks>
    bool IsTimeTranslationInvariant { get; }

    /// <summary>Resolves required canonical membership and node facts under the shared inspection authority.</summary>
    ValueTask<GraphJourneyNodeFacts<TNodeKey>> InspectJourneyNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    /// <summary>Opens a bounded temporal cursor after its consumer reserves administration.</summary>
    ValueTask<IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>> OpenJourneyEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
