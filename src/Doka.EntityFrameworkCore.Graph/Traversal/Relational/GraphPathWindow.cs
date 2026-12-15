namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads complete incident lists from one bounded native key range per operation.</summary>
/// <remarks>
/// Only exact, static paths with integral physical keys use this source. Core still owns all
/// relaxations, predecessor selection, tie breaking and exact arithmetic.
/// </remarks>
internal sealed partial class GraphPathWindow<TNodeKey, TEdgeKey, TCost> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private const int PageSize = 128;
    private readonly IProperty? _cost;
    private readonly GraphSourceDescriptor _edge;
    private readonly IQueryable _edges;
    private readonly IProperty _key;
    private readonly IQueryable _nodes;
    private readonly Action<GraphExecutionScope, CancellationToken> _validate;
    private bool _descending;
    private GraphTraversalDirection _direction;
    private bool _disabled;
    private bool _observed;
    private TNodeKey _previous = default!;
    private GraphRelationalRows<Row>? _rows;

    private GraphPathWindow(
        IQueryable nodes,
        IProperty key,
        IQueryable edges,
        GraphSourceDescriptor edge,
        IProperty? cost,
        Action<GraphExecutionScope, CancellationToken> validate
    )
    {
        _nodes = nodes;
        _key = key;
        _edges = edges;
        _edge = edge;
        _cost = cost;
        _validate = validate;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _rows?.Dispose();
        _rows = null;
        _disabled = true;
    }

    /// <summary>Requires direct native identity, stable membership and the default unbounded solver.</summary>
    internal static GraphPathWindow<TNodeKey, TEdgeKey, TCost>? Create<TGraphKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        IProperty? cost = null
    )
        where TGraphKey : notnull
    {
        var binding = request.Binding;

        if (!GraphPathLayout.Supports(request, source)
            || (cost is not null && cost.ClrType != typeof(TCost)))
        {
            return null;
        }

        var node = source.NodeSources[0];
        var edge = source.EdgeSources[0];

        return new GraphPathWindow<TNodeKey, TEdgeKey, TCost>(
            GraphRelationalSourceQuery.Root(binding.Context, node, binding.GraphInstance),
            node.Key!.Properties[0].Metadata,
            GraphRelationalSourceQuery.Root(binding.Context, edge, binding.GraphInstance),
            edge,
            cost,
            source.ValidatePathWindow);
    }

    // WHY: Disabled windows, limited scopes and cached ranges return before the first await. Measured on .NET 10.0.15
    // (Release, 200,000 calls): a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for
    // Task<T>; a suspending call allocates 104 B against 96 B.
    /// <summary>Falls back when a range has no locality or splits the requested incident list.</summary>
    internal async ValueTask<Cursor?> TryOpenAsync(
        TNodeKey node,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (_disabled
            || execution is not { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null })
        {
            return null;
        }

        _validate(execution, cancellationToken);

        // WHY: One-hop searches should not pay for unrelated rows. Learn the scan direction from
        // actual expansions, including chains whose identifiers decrease along forward edges.
        if (!_observed
            || direction != _direction)
        {
            _rows?.Dispose();
            _rows = null;
            _observed = true;
            _direction = direction;
            _previous = node;

            return null;
        }

        var descending = Comparer<TNodeKey>.Default.Compare(node, _previous) < 0;
        _previous = node;

        if (_rows is not null)
        {
            if (Find(node) is { } hit)
            {
                return new Cursor(this, execution, hit);
            }

            // WHY: Disconnected keys can turn read-ahead into repeated unrelated work.
            // Only continue a range at its boundary or beyond it, in the observed direction.
            if (descending != _descending
                || Compare(_rows[^1].Anchor, node) > 0)
            {
                Dispose();

                return null;
            }

            _rows.Dispose();
            _rows = null;
        }

        _descending = descending;
        _rows = await GraphRelationalRows<Row>
            .ReadAsync(Query(node), execution, PageSize + 1, cancellationToken)
            .ConfigureAwait(false);

        _validate(execution, cancellationToken);

        if (_rows is { Count: > 0 }
            && Find(node) is { } range)
        {
            return new Cursor(this, execution, range);
        }

        // WHY: A single high-degree anchor can span arbitrary pages. Never publish its prefix.
        Dispose();

        return null;
    }

    private (int Offset, int Count)? Find(
        TNodeKey node
    )
    {
        var rows = _rows!;
        var start = 0;
        var end = rows.Count;

        while (start < end)
        {
            var middle = start + (end - start) / 2;

            if (Compare(rows[middle].Anchor, node) < 0)
            {
                start = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        end = start;

        while (end < rows.Count
            && Compare(rows[end].Anchor, node) == 0)
        {
            end++;
        }

        return end == start || end == PageSize + 1
            ? null
            : (start, end - start);
    }

    private int Compare(
        TNodeKey left,
        TNodeKey right
    ) => _descending
        ? Comparer<TNodeKey>.Default.Compare(right, left)
        : Comparer<TNodeKey>.Default.Compare(left, right);
}
