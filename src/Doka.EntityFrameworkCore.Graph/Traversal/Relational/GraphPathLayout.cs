namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Requires plain integral keys with exact native equality and one principal per coordinate.</summary>
internal static class GraphPathLayout
{
    /// <summary>Requires exact native endpoint keys and an unrestricted structural search.</summary>
    internal static bool Supports<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var binding = request.Binding;

        return request.IsUnfilteredStatic
            && binding.Options is
                { Algorithms: null, MaxElapsedTime: null, MaxExaminedTransitions: null, MaxRetainedSearchStates: null }
            && binding.Descriptor is { Kind: GraphKind.Directed, IsMultigraph: false, Adjacency: null }
            && typeof(TEdgeKey) == typeof(SimpleEdgeKey<TNodeKey>)
            && source.NodeSources is [var node]
            && source.EdgeSources is [{ EdgeKind: null } edge]
            && Covers<TNodeKey>(node, edge);
    }

    internal static bool Covers<TNodeKey>(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge
    ) => (typeof(TNodeKey) == typeof(long) || typeof(TNodeKey) == typeof(int))
        && Direct<TNodeKey>(node.Key)
        && Direct<TNodeKey>(edge.SourceKey)
        && Direct<TNodeKey>(edge.TargetKey)
        && GraphRelationalFactLayout.Covers(node, edge)
        && !GraphRelationalNativeGraphDomains.Needs(node)
        && !GraphRelationalNativeGraphDomains.Needs(edge);

    private static bool Direct<TNodeKey>(
        GraphKeyDescriptor? key
    ) => key is
        {
            BindingKind: GraphEndpointBindingKind.Direct,
            Components: [{ Comparison: null, Path.Count: 0, Property: { } property }],
        }
        && property.ClrType == typeof(TNodeKey)
        && key.CanonicalType == typeof(TNodeKey);
}
