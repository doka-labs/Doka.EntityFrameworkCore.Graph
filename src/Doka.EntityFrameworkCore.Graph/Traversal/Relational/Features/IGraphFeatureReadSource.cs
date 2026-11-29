namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exposes bounded feature projections without transferring native query or session authority.</summary>
internal interface IGraphFeatureReadSource<TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Opens one original population with only explicitly selected scalar roles.</summary>
    IGraphFeatureCursor<TNodeKey> Open(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    );

    /// <summary>Opens one native canonical node operand with only explicitly selected scalar roles.</summary>
    IGraphFeatureCursor<TNodeKey> OpenNode(
        TNodeKey key,
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    );

    /// <summary>Opens declared children through the exact live parent page's native correspondence.</summary>
    IGraphFeatureCursor<TNodeKey> OpenOwned(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    );

    /// <summary>Reads a structured recurrence and its explicit native clear-assignment condition.</summary>
    IGraphFeatureCursor<TNodeKey> OpenOwnedRecurrences(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents
    );

    /// <summary>Reads each traversed occurrence's target through its original native edge page.</summary>
    IGraphFeatureCursor<TNodeKey> OpenTargets(
        IGraphFeaturePage<TNodeKey> edges,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles,
        TNodeKey current,
        GraphTraversalDirection direction
    );
}

/// <summary>Retains one exact original or owned-row page until its consumer releases it.</summary>
internal interface IGraphFeaturePage<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    /// <summary>Gets the actual mapped source whose original or owned rows this page projects.</summary>
    GraphSourceDescriptor Source { get; }

    /// <summary>Gets the bounded row count while this page retains its native correspondence.</summary>
    int Count { get; }

    /// <summary>Gets selected scalar values and original/parent ordinals until this owner is disposed.</summary>
    IReadOnlyList<GraphRelationalFeatureRow<TNodeKey>> Rows { get; }
}

/// <summary>Reads a finite native relation in bounded pages under the existing execution owner.</summary>
internal interface IGraphFeatureCursor<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    ValueTask<IGraphFeaturePage<TNodeKey>?> ReadAsync(
        int maximum,
        CancellationToken cancellationToken
    );
}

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

/// <summary>Keeps selected scalar facts aligned with the current charged original edge batch.</summary>
internal interface IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the selected facts for exactly the current original batch, or null before a batch.</summary>
    IGraphFeaturePage<TNodeKey>? CurrentFeatures { get; }
}

/// <summary>Shares projected integrity facts while native adapters retain their actual original-row types.</summary>
internal interface IGraphFeatureEdgeFacts<out TNodeKey>
    where TNodeKey : notnull
{
    TNodeKey Source { get; }
    TNodeKey Target { get; }
    EdgeKind Kind { get; }
    bool SourceExists { get; }
    bool TargetExists { get; }
    bool SourceAdmitted { get; }
    bool TargetAdmitted { get; }
    bool EdgeAdmitted { get; }
    int SourceClaims { get; }
    int TargetClaims { get; }
}
