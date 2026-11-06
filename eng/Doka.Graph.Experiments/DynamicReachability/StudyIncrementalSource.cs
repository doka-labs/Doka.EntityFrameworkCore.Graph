namespace Doka.Graph.Experiments;

/// <summary>Maintains one exact source tree with SI subtree invalidation and backward repair.</summary>
/// <remarks>The bound rho decides whether an affected tree subtree is repaired or rebuilt.</remarks>
internal sealed class StudyIncrementalSource
{
    private readonly StudyGraph _graph;
    private readonly Dictionary<long, StudyEdge> _parent = [];
    private readonly HashSet<long> _reachable = [];
    private readonly bool _reverse;
    private readonly decimal _rho;
    private readonly long _source;

    internal StudyIncrementalSource(
        StudyGraph graph,
        long source,
        bool reverse,
        decimal rho = .25m
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rho, 0m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rho, 1m);
        _graph = graph;
        _source = source;
        _reverse = reverse;
        _rho = rho;
        Rebuild();
    }

    internal int ReachableCount => _reachable.Count;
    internal int ParentCount => _parent.Count;
    internal long Rebuilds { get; private set; }
    internal long Repairs { get; private set; }

    internal bool Contains(
        long node
    ) => _reachable.Contains(node);

    internal void Insert(
        StudyEdge edge
    )
    {
        var from = Tail(edge);
        var to = Head(edge);

        if (_reachable.Contains(from)
            && _reachable.Add(to))
        {
            _parent.Add(to, edge);
            Fill(to);
        }
    }

    internal void Delete(
        StudyEdge edge
    )
    {
        var head = Head(edge);

        if (!_parent.TryGetValue(head, out var parent)
            || parent.Id != edge.Id)
        {
            return;
        }

        // WHY: Before invalidation, the parent relation identifies precisely the lost tree subtree.
        // Other paths can rescue these vertices; losing a tree arc does not establish unreachability.
        var children = new Dictionary<long, List<long>>();

        foreach (var pair in _parent)
        {
            var tail = Tail(pair.Value);

            if (!children.TryGetValue(tail, out var list))
            {
                list = [];
                children.Add(tail, list);
            }

            list.Add(pair.Key);
        }

        var lost = new List<long>();
        var pending = new Stack<long>();
        pending.Push(head);

        while (pending.TryPop(out var node))
        {
            lost.Add(node);

            if (children.TryGetValue(node, out var list))
            {
                for (var index = list.Count - 1; index >= 0; index--)
                {
                    pending.Push(list[index]);
                }
            }
        }

        if (lost.Count > _rho * _graph.NodeCount)
        {
            Rebuild();

            return;
        }

        // WHY: The affected preorder list is owned and stable while tree records are invalidated.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < lost.Count; index++)
        {
            _reachable.Remove(lost[index]);
            _parent.Remove(lost[index]);
        }

        Repairs++;

        var unreachable = new HashSet<long>();

        // WHY: Reverse preorder and successful forward filling bind the SI R/SF variant explicitly.
        for (var index = lost.Count - 1; index >= 0; index--)
        {
            var node = lost[index];

            if (!_reachable.Contains(node)
                && !unreachable.Contains(node))
            {
                var failed = Repair(node);

                if (failed is not null)
                {
                    unreachable.UnionWith(failed);
                }
            }
        }
    }

    internal void Rebuild()
    {
        _parent.Clear();
        _reachable.Clear();
        Rebuilds++;

        if (!_graph.Nodes.Contains(_source))
        {
            return;
        }

        _reachable.Add(_source);
        Fill(_source);
    }

    private void Fill(
        long start
    )
    {
        var pending = new Queue<long>();
        pending.Enqueue(start);

        while (pending.TryDequeue(out var node))
        {
            var edges = _graph.Adjacent(node, _reverse);

            // WHY: Consume the indexed incidence list directly without an iterator adapter.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < edges.Count; index++)
            {
                var edge = edges[index];
                var next = Head(edge);

                if (_reachable.Add(next))
                {
                    _parent.Add(next, edge);
                    pending.Enqueue(next);
                }
            }
        }
    }

    private HashSet<long>? Repair(
        long start
    )
    {
        var pending = new Queue<long>();
        var visited = new HashSet<long> { start };
        pending.Enqueue(start);

        while (pending.TryDequeue(out var node))
        {
            var predecessors = _graph.Adjacent(node, !_reverse);

            // WHY: The reverse incidence list is already an indexed, owned study buffer.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < predecessors.Count; index++)
            {
                var edge = predecessors[index];
                var prior = Tail(edge);

                if (_reachable.Contains(prior))
                {
                    // WHY: Forward filling from a proven reachable ancestor restores every reachable
                    // unknown on the found path and its descendants without guessing tree-edge order.
                    Fill(prior);

                    return null;
                }

                if (visited.Add(prior))
                {
                    pending.Enqueue(prior);
                }
            }
        }

        return visited;
    }

    private long Tail(
        StudyEdge edge
    ) => _reverse
        ? edge.To
        : edge.From;

    private long Head(
        StudyEdge edge
    ) => _reverse
        ? edge.From
        : edge.To;
}
