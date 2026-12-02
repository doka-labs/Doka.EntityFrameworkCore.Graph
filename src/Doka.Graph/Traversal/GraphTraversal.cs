namespace Doka.Graph;

/// <summary>Coordinates structural terminals over one operation-bound source and shared execution policy.</summary>
internal sealed partial class GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphQueryOptions? _defaults;
    private readonly GraphQueryOptions? _hardLimits;
    private readonly IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TimeProvider? _timeProvider;

    /// <summary>Binds an immutable read contract without starting execution or owning the host context.</summary>
    internal GraphTraversal(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(source.Rules);
        ArgumentNullException.ThrowIfNull(source.NodeComparer);
        ArgumentNullException.ThrowIfNull(source.EdgeComparer);
        defaults?.Validate();
        hardLimits?.Validate();

        _source = source;
        _defaults = defaults;
        _hardLimits = hardLimits;
        _timeProvider = timeProvider;
    }

    /// <summary>Names only terminal modes actively consumed by this coordinator.</summary>
    private enum RequestKind
    {
        Reachability,
        ReachableSet,
        Neighbors,
        Edges,
        Path,
    }
}
