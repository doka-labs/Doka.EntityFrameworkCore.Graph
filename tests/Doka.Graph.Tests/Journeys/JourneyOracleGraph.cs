namespace Doka.Graph.Tests;

/// <summary>Owns a tiny closed literal graph; no search horizon is added to its declared availability.</summary>
internal sealed class JourneyOracleGraph
{
    private readonly Dictionary<string, JourneyOracleNode> _nodes;

    internal JourneyOracleGraph(
        IReadOnlyList<JourneyOracleNode> nodes,
        IReadOnlyList<JourneyOracleEdge> edges,
        GraphKind kind = GraphKind.Directed,
        bool allowSelfLoops = true,
        bool isMultigraph = true,
        IEqualityComparer<string>? nodeComparer = null,
        string graphKey = "fixture"
    )
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(graphKey);

        if (kind is not (GraphKind.Directed or GraphKind.Undirected or GraphKind.Mixed))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        NodeComparer = nodeComparer ?? StringComparer.Ordinal;
        _nodes = new Dictionary<string, JourneyOracleNode>(NodeComparer);
        var copiedNodes = new JourneyOracleNode[nodes.Count];

        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];

            if (node.MinimumTransferTicks is < 0
                || node.MaximumStayTicks is < 0)
            {
                throw new ArgumentException("Literal node limits must be nonnegative.", nameof(nodes));
            }

            copiedNodes[index] = node with { Availability = Copy(node.Availability) };
            _nodes.Add(node.Key, copiedNodes[index]);
        }

        var copiedEdges = new JourneyOracleEdge[edges.Count];
        var keys = new HashSet<int>();

        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var source = Node(edge.Source);
            var target = Node(edge.Target);

            if (!keys.Add(edge.Key)
                || edge.Kind is not (EdgeKind.Directed or EdgeKind.Undirected)
                || edge.AvailabilityRule is not (null
                    or GraphEdgeAvailabilityRule.AtDeparture
                    or GraphEdgeAvailabilityRule.Throughout)
                || (kind is GraphKind.Directed && edge.Kind is not EdgeKind.Directed)
                || (kind is GraphKind.Undirected && edge.Kind is not EdgeKind.Undirected)
                || (!allowSelfLoops && NodeComparer.Equals(source.Key, target.Key)))
            {
                throw new ArgumentException("The literal originals violate their declared structure.", nameof(edges));
            }

            var sections = new JourneyOracleSection[edge.Sections.Count];

            for (var sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
            {
                var section = edge.Sections[sectionIndex];

                if (section.Denominator <= 0)
                {
                    throw new ArgumentException("A literal rational denominator must be positive.", nameof(edges));
                }

                sections[sectionIndex] = section;
            }

            copiedEdges[index] = edge with
            {
                Source = source.Key,
                Target = target.Key,
                Availability = Copy(edge.Availability)!,
                Sections = Array.AsReadOnly(sections),
            };
        }

        Kind = kind;
        AllowSelfLoops = allowSelfLoops;
        IsMultigraph = isMultigraph;
        GraphKey = graphKey;
        Nodes = Array.AsReadOnly(copiedNodes);
        Edges = Array.AsReadOnly(copiedEdges);
    }

    internal IReadOnlyList<JourneyOracleNode> Nodes { get; }

    internal IReadOnlyList<JourneyOracleEdge> Edges { get; }

    internal GraphKind Kind { get; }

    internal bool AllowSelfLoops { get; }

    internal bool IsMultigraph { get; }

    internal string GraphKey { get; }

    internal IEqualityComparer<string> NodeComparer { get; }

    /// <summary>Resolves a required literal key to its independently declared canonical population member.</summary>
    internal JourneyOracleNode Node(
        string key
    ) => _nodes.TryGetValue(key, out var node)
        ? node
        : throw new ArgumentException("A required literal node is undeclared.", nameof(key));

    private static ReadOnlyCollection<JourneyOracleWindow>? Copy(
        IReadOnlyList<JourneyOracleWindow>? windows
    )
    {
        if (windows is null)
        {
            return null;
        }

        var copy = new JourneyOracleWindow[windows.Count];

        for (var index = 0; index < copy.Length; index++)
        {
            copy[index] = windows[index];
        }

        return Array.AsReadOnly(copy);
    }
}
