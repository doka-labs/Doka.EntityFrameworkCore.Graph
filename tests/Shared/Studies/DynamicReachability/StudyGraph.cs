namespace Doka.Graph.Studies;

/// <summary>Owns every original edge identity; parallel originals remain distinct during deletion.</summary>
internal sealed class StudyGraph
{
    private readonly Dictionary<long, StudyEdge> _edges = [];
    private readonly Dictionary<long, List<StudyEdge>> _incoming = [];
    private readonly Dictionary<long, List<StudyEdge>> _outgoing = [];

    internal IReadOnlyDictionary<long, StudyEdge> Edges => _edges;
    internal IEnumerable<long> Nodes => _outgoing.Keys;
    internal int NodeCount => _outgoing.Count;
    internal long Version { get; private set; }

    internal void AddNode(
        long node
    )
    {
        if (_outgoing.TryAdd(node, []))
        {
            _incoming.Add(node, []);
            Version++;
        }
    }

    internal void Add(
        StudyEdge edge
    )
    {
        if (_edges.ContainsKey(edge.Id))
        {
            throw new InvalidOperationException("An original identity is already present.");
        }

        AddNode(edge.From);
        AddNode(edge.To);
        _edges.Add(edge.Id, edge);
        _outgoing[edge.From]
            .Add(edge);

        _incoming[edge.To]
            .Add(edge);

        Version++;
    }

    internal StudyEdge Remove(
        long id
    )
    {
        var edge = _edges[id];
        _edges.Remove(id);
        _outgoing[edge.From]
            .Remove(edge);

        _incoming[edge.To]
            .Remove(edge);

        Version++;

        return edge;
    }

    internal void RemoveNode(
        long node
    )
    {
        var incident = new HashSet<long>();

        var outgoing = _outgoing[node];
        var incoming = _incoming[node];

        // WHY: Capture original IDs from owned incidence lists before their destructive updates.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < outgoing.Count; index++)
        {
            incident.Add(outgoing[index].Id);
        }

        // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
        // are not arrays.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < incoming.Count; index++)
        {
            incident.Add(incoming[index].Id);
        }

        foreach (var id in incident)
        {
            Remove(id);
        }

        _outgoing.Remove(node);
        _incoming.Remove(node);
        Version++;
    }

    internal IReadOnlyList<StudyEdge> Adjacent(
        long node,
        bool reverse
    ) => reverse
        ? _incoming[node]
        : _outgoing[node];

    internal HashSet<long> Reach(
        long start,
        bool reverse = false
    )
    {
        var reached = new HashSet<long>();

        if (!_outgoing.ContainsKey(start))
        {
            return reached;
        }

        var pending = new Queue<long>();
        reached.Add(start);
        pending.Enqueue(start);

        while (pending.TryDequeue(out var node))
        {
            var edges = Adjacent(node, reverse);

            // WHY: Consume the indexed incidence list directly without an iterator adapter.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < edges.Count; index++)
            {
                var next = reverse
                    ? edges[index].From
                    : edges[index].To;

                if (reached.Add(next))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return reached;
    }
}

/// <summary>Distinguishes an edge's storage identity from its endpoint pair.</summary>
internal readonly record struct StudyEdge(
    long Id,
    long From,
    long To
);
