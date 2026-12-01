namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Extends a structural source only for explicitly selected scalar and temporal reads.</summary>
internal interface IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the complete participating node sources whose native rows establish canonical identity.</summary>
    IReadOnlyList<GraphSourceDescriptor> NodeSources { get; }

    /// <summary>Gets the complete original edge sources used by this qualified graph definition.</summary>
    IReadOnlyList<GraphSourceDescriptor> EdgeSources { get; }

    /// <summary>Borrows selected-feature IO from this exact initialized structural operation owner.</summary>
    IGraphFeatureReadSource<TNodeKey> Features(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    /// <summary>Reads selected facts beside the same charged structural original occurrences.</summary>
    ValueTask<IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>> OpenFeatureEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> roles,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
