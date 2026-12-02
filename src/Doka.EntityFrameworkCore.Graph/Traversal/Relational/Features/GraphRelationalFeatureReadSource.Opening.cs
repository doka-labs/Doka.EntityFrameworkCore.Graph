namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.Open(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => Open(source, roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenOwned(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => OpenOwned(source, RequirePage(parents), roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenOwnedRecurrences(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents
    ) => OpenOwnedRecurrences(source, RequirePage(parents));

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenNode(
        TNodeKey key,
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => OpenNode(key, source, roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenTargets(
        IGraphFeaturePage<TNodeKey> edges,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles,
        TNodeKey current,
        GraphTraversalDirection direction
    ) => OpenTargets(RequirePage(edges), nodes, roles, current, direction);

    /// <summary>Reads every participating original of one actual source in bounded native pages.</summary>
    internal Cursor Open(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(source, roles);

        if (GraphSourceScope.IsAuxiliary(source.Kind))
        {
            throw Invalid("An auxiliary feature read requires its bounded actual owner page.");
        }

        var root = _source.Identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "featureOriginal");

        return new Cursor(
            this,
            source,
            roles,
            root,
            row,
            row,
            Expression.Constant(-1),
            null);
    }

    /// <summary>Selects one node operand through its complete actual native canonical binding.</summary>
    private Cursor OpenNode(
        TNodeKey key,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(nodes, roles);

        if (nodes.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("A node feature operand requires an actual node source.");
        }

        var row = Expression.Parameter(nodes.Metadata.ClrType, "featureNodeOperand");
        var predicate = _source.Identity.Matches(nodes.Key!, row, key);
        var root = GraphRelationalSourceQuery.Where(_source.Identity.Root(nodes), Expression.Lambda(predicate, row));

        return new Cursor(
            this,
            nodes,
            roles,
            root,
            row,
            row,
            Expression.Constant(-1),
            null);
    }

    /// <summary>Reads declared children for all rows of one actual parent page in one native relation.</summary>
    private Cursor OpenOwned(
        GraphSourceDescriptor child,
        Page parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(child, roles);

        return Owned(child, parents, roles);
    }

    /// <summary>Projects an actual recurrence and its shared native clear-assignment test for bounded owners.</summary>
    private Cursor OpenOwnedRecurrences(
        GraphSourceDescriptor child,
        Page parents
    )
    {
        RequireSource(child, []);

        if (child.Kind is not GraphSourceKind.Recurrence)
        {
            throw Invalid("A recurrence feature read requires its actual recurrence source.");
        }

        var read = child.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRead);

        return Owned(child, parents, [read, GraphRelationalFeatureDecoding.RecurrenceClearTest(child)]);
    }

    private static Page RequirePage(
        IGraphFeaturePage<TNodeKey> page
    ) => page as Page
        ?? throw Invalid("A feature child requires its actual native parent page owner.");

    private Cursor Owned(
        GraphSourceDescriptor child,
        Page parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        parents.RequireCurrent(this);
        var chain = GraphSourceScope.Resolve(_request.Binding.Descriptor, child);

        if (chain.Count < 2
            || !ReferenceEquals(chain[1], parents.Source))
        {
            throw Invalid("A feature child requires its exact declared parent page.");
        }

        return Join(child, parents, roles, (owner, feature) => OwnerMatch(child, feature, parents, owner));
    }

    /// <summary>Reads actual target-node facts for every original edge occurrence in a bounded page.</summary>
    private Cursor OpenTargets(
        Page edges,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles,
        TNodeKey current,
        GraphTraversalDirection direction
    )
    {
        RequireSource(nodes, roles);
        edges.RequireCurrent(this);

        if (edges.Source.Kind is not GraphSourceKind.Edge
            || nodes.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("Target feature reads require original edge and node sources.");
        }

        return Join(
            nodes,
            edges,
            roles,
            (edge, node) =>
            {
                var kind = GraphRelationalProjection.EdgeKind(edges.Source, edge, _request.Binding.Descriptor.Kind);
                var orientation = GraphFeatureTargetSelection.Orientation(kind, direction);

                return GraphFeatureTargetSelection.Match(
                    edges.Source,
                    nodes,
                    edge,
                    node,
                    orientation,
                    _source.Identity.Matches(edges.Source.SourceKey!, edge, current));
            });
    }
}
