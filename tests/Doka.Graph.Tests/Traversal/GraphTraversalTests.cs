namespace Doka.Graph.Tests;

/// <summary>Checks structural traversal against independently evaluated finite relation algebra.</summary>
public sealed partial class GraphTraversalTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly string[] s_namedNodes = ["User", "Group", "Root"];
    private static readonly int[] s_nodeSeven = [7];
    private static readonly int[] s_nodeZero = [0];
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];
    private static readonly int[] s_nodesZeroOneTwoThree = [0, 1, 2, 3];
    private static readonly string[] s_userNode = ["User"];

    public static TheoryData<int, GraphKind, int, int> ReachabilityCases { get; }
        = CreateCases();

    internal static GraphReadSourceFixture<int> Chain() => new(
        s_nodesZeroOneTwo,
        new[] { new TestEdge<int>(1, 0, 1), new TestEdge<int>(2, 1, 2) }) { BatchSize = 1 };

    internal static List<TestEdge<int>> BuildEdges(
        int mask,
        GraphKind kind
    )
    {
        List<TestEdge<int>> edges = [];
        var bit = 0;

        for (var source = 0; source < 3; source++)
        {
            for (var target = 0; target < 3; target++)
            {
                if (kind is GraphKind.Undirected
                    || (kind is GraphKind.Mixed && source == target))
                {
                    continue;
                }

                if ((mask & (1 << bit++)) != 0)
                {
                    edges.Add(new TestEdge<int>(bit, source, target));
                }
            }
        }

        if (kind is GraphKind.Undirected or GraphKind.Mixed)
        {
            for (var source = 0; source < 3; source++)
            {
                for (var target = kind is GraphKind.Mixed
                        ? source + 1
                        : source;
                    target < 3;
                    target++)
                {
                    if ((mask & (1 << bit++)) != 0)
                    {
                        edges.Add(new TestEdge<int>(bit, source, target, EdgeKind.Undirected));
                    }
                }
            }
        }

        return edges;
    }

    internal static bool[,] Closure(
        IReadOnlyList<TestEdge<int>> edges,
        GraphTraversalDirection direction
    )
    {
        var relation = new bool[3, 3];

        for (var node = 0; node < 3; node++)
        {
            relation[node, node] = true;
        }

        // WHY: Read indexed edges directly while initializing the independent traversal relation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var reverse = direction is GraphTraversalDirection.Reverse;
            relation[reverse
                    ? edge.Target
                    : edge.Source,
                reverse
                    ? edge.Source
                    : edge.Target] = true;

            if (edge.Kind is EdgeKind.Undirected)
            {
                relation[edge.Source, edge.Target] = true;
                relation[edge.Target, edge.Source] = true;
            }
        }

        for (var pivot = 0; pivot < 3; pivot++)
        {
            for (var source = 0; source < 3; source++)
            {
                for (var target = 0; target < 3; target++)
                {
                    relation[source, target] |= relation[source, pivot] && relation[pivot, target];
                }
            }
        }

        return relation;
    }

    private static HashSet<int> NodeKeys(
        IReadOnlyList<NodeReference<string, int>> nodes
    )
    {
        var keys = new HashSet<int>();

        // WHY: Read the indexed node batch directly while collecting its canonical keys.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Count; index++)
        {
            keys.Add(nodes[index].Key);
        }

        return keys;
    }

    private static TheoryData<int, GraphKind, int, int> CreateCases()
    {
        var cases = new TheoryData<int, GraphKind, int, int>();

        foreach (var kind in new[] { GraphKind.Directed, GraphKind.Undirected, GraphKind.Mixed })
        {
            var combinations = kind is GraphKind.Undirected
                ? 64
                : 512;

            for (var mask = 0; mask < combinations; mask++)
            {
                for (var direction = 0; direction < 2; direction++)
                {
                    for (var start = 0; start < 3; start++)
                    {
                        cases.Add(mask, kind, direction, start);
                    }
                }
            }
        }

        return cases;
    }

    private static GraphReadSourceFixture<int> MixedDirectSource() => new(
        s_nodesZeroOneTwoThree,
        new[]
        {
            new TestEdge<int>(1, 0, 1),
            new TestEdge<int>(2, 0, 1),
            new TestEdge<int>(3, 1, 0),
            new TestEdge<int>(4, 2, 0, EdgeKind.Undirected),
            new TestEdge<int>(5, 0, 0, EdgeKind.Undirected),
            new TestEdge<int>(6, 3, 0),
        },
        new GraphRules(GraphKind.Mixed, true, true));

    /// <summary>Models qualified identity aliases only; it makes no database-collation claim.</summary>
    private sealed class QualifiedTestEdgeComparer : IEqualityComparer<int>
    {
        public bool Equals(
            int x,
            int y
        ) => x % 100 == y % 100;

        public int GetHashCode(
            int obj
        ) => obj % 100;
    }
}
