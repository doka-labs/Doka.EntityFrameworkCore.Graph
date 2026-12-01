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
