namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the exact static path terminal whose complete support is inspected.</summary>
[PublicAPI]
public enum PathQueryOperation
{
    /// <summary>Inspect admissible path finding.</summary>
    Find,

    /// <summary>Inspect minimum-edge path finding.</summary>
    Shortest,

    /// <summary>Inspect explicitly exploratory admissible path finding.</summary>
    ExploreFind,

    /// <summary>Inspect explicitly exploratory minimum-edge path finding.</summary>
    ExploreShortest,
}

/// <summary>Describes structural path terminals using the existing core result and witness authority.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphPathQuery<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphScope<TGraphKey, TNodeKey, TEdgeKey> _scope;
    private readonly TNodeKey _source;
    private readonly TNodeKey _target;

    internal GraphPathQuery(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey source,
        TNodeKey target
    )
    {
        _scope = scope;
        _source = source;
        _target = target;
    }

    /// <summary>Finds an admissible path without claiming an unrequested cost or temporal optimum.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>A proved core Found or NoRoute result after complete cleanup.</returns>
    public Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> FindAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphStructuralOperation.FindPath, cancellationToken);

    /// <summary>Finds a path with the minimum number of traversed edges.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>A proved core minimum-edge path or NoRoute result.</returns>
    public Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> ShortestAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphStructuralOperation.ShortestPath, cancellationToken);

    /// <summary>Explores admissible path finding without converting an incomplete stop to NoRoute.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>The existing core path exploration result and explicit stop state.</returns>
    public Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreFindAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphStructuralOperation.FindPath, cancellationToken);

    /// <summary>Explores minimum-edge path finding under the same host caps and witness accounting.</summary>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>A proved result or an explicitly undecided core exploration result.</returns>
    public Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreShortestAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphStructuralOperation.ShortestPath, cancellationToken);

    /// <summary>Inspects the selected terminal using the same qualifier as actual execution, without data IO.</summary>
    /// <param name="operation">The exact or exploratory path terminal to inspect.</param>
    /// <returns>The complete combination's support status and remaining requirements.</returns>
    public GraphSupport InspectSupport(
        PathQueryOperation operation
    )
    {
        var (kind, exploratory) = operation switch
        {
            PathQueryOperation.Find => (GraphStructuralOperation.FindPath, false),
            PathQueryOperation.Shortest => (GraphStructuralOperation.ShortestPath, false),
            PathQueryOperation.ExploreFind => (GraphStructuralOperation.FindPath, true),
            PathQueryOperation.ExploreShortest => (GraphStructuralOperation.ShortestPath, true),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        var request = _scope.CreateRequest(kind, _source, _target, exploratory);

        return request
            .Binding
            .ResolveExecutor()
            .Qualify(request);
    }

    private Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
        GraphStructuralOperation operation,
        CancellationToken cancellationToken
    )
    {
        var request = _scope.CreateRequest(operation, _source, _target, false);

        return request
            .Binding
            .ResolveExecutor()
            .FindPathAsync(request, cancellationToken);
    }

    private Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreAsync(
        GraphStructuralOperation operation,
        CancellationToken cancellationToken
    )
    {
        var request = _scope.CreateRequest(operation, _source, _target, true);

        return request
            .Binding
            .ResolveExecutor()
            .ExplorePathAsync(request, cancellationToken);
    }
}
