namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Extends a structural source only for explicitly selected scalar and temporal reads.</summary>
internal interface
    IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> : IGraphRelationalReadSource<TGraphKey, TNodeKey,
    TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the complete participating node sources whose native rows establish canonical identity.</summary>
    IReadOnlyList<GraphSourceDescriptor> NodeSources { get; }

    /// <summary>Gets the complete original edge sources used by this qualified graph definition.</summary>
    IReadOnlyList<GraphSourceDescriptor> EdgeSources { get; }

    /// <summary>Checks the active snapshot and operation at each bounded path-window handoff.</summary>
    void ValidatePathWindow(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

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
