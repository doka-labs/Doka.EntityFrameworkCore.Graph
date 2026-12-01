namespace Doka.Graph.Tests;

public sealed partial class GraphCostOracleTests
{
    /// <summary>Enumerates every six-arc three-node relation with absent, negative, zero or positive costs.</summary>
    public static IEnumerable<TheoryDataRow<int, bool>> SignedCases
    {
        get
        {
            for (var code = 0; code < 4096; code++)
            {
                yield return new TheoryDataRow<int, bool>(code, false);
                yield return new TheoryDataRow<int, bool>(code, true);
            }
        }
    }

    /// <summary>Enumerates every six-arc three-node relation with absent, zero or positive costs.</summary>
    public static IEnumerable<TheoryDataRow<int>> NonnegativeCases
    {
        get
        {
            for (var code = 0; code < 729; code++)
            {
                yield return new TheoryDataRow<int>(code);
            }
        }
    }

    /// <summary>Supplies original-identity, direction and negative-cycle fixtures beyond the directed matrix.</summary>
    public static IEnumerable<TheoryDataRow<int, bool>> OrientationCases
    {
        get
        {
            for (var scenario = 0; scenario < 8; scenario++)
            {
                yield return new TheoryDataRow<int, bool>(scenario, false);
                yield return new TheoryDataRow<int, bool>(scenario, true);
            }
        }
    }

    /// <summary>Exercises each independent weighted candidate against the same exhaustive three-node oracle.</summary>
    public static IEnumerable<TheoryDataRow<int, int, bool>> SignedCandidateCases
    {
        get
        {
            for (var code = 0; code < 4096; code++)
            {
                foreach (var strategy in new[] { 2, 1, 6, 5 })
                {
                    yield return new TheoryDataRow<int, int, bool>(code, strategy, false);
                    yield return new TheoryDataRow<int, int, bool>(code, strategy, true);
                }
            }
        }
    }

    /// <summary>Exercises duplicate-free exact and compact heaps on every nonnegative three-node graph.</summary>
    public static IEnumerable<TheoryDataRow<int, bool>> IndexedCandidateCases
    {
        get
        {
            for (var code = 0; code < 729; code++)
            {
                yield return new TheoryDataRow<int, bool>(code, false);
                yield return new TheoryDataRow<int, bool>(code, true);
            }
        }
    }

    /// <summary>Supplies both traversal orientations and all exact frontier/arithmetic combinations.</summary>
    public static IEnumerable<TheoryDataRow<int, int, bool>> BidirectionalCandidateCases
    {
        get
        {
            for (var code = 0; code < 729; code++)
            {
                foreach (var candidate in new[] { 16, 20, 24, 28 })
                {
                    yield return new TheoryDataRow<int, int, bool>(code, candidate, false);
                    yield return new TheoryDataRow<int, int, bool>(code, candidate, true);
                }
            }
        }
    }

    /// <summary>Builds raw original facts from a finite code without asking either solver for expected data.</summary>
    private static CostTestEdge<int, long>[] BuildEncoded(
        int code,
        bool signed
    )
    {
        List<CostTestEdge<int, long>> edges = [];
        var radix = signed
            ? 4
            : 3;

        var key = 0;

        for (var source = 0; source < 3; source++)
        {
            for (var target = 0; target < 3; target++)
            {
                if (source == target)
                {
                    continue;
                }

                var digit = code % radix;
                code /= radix;
                key++;

                if (digit == 0)
                {
                    continue;
                }

                var cost = signed
                    ? digit switch { 1 => -2L, 2 => 0L, _ => 3L }
                    : digit switch { 1 => 0L, _ => 3L };

                edges.Add(new CostTestEdge<int, long>(key, source, target, cost));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }

    /// <summary>Uses literal tenths so the decimal oracle operates on independent integer coefficients.</summary>
    private static CostTestEdge<int, decimal>[] DecimalEdges(
        CostTestEdge<int, long>[] coefficients
    )
    {
        var edges = new CostTestEdge<int, decimal>[coefficients.Length];

        for (var index = 0; index < edges.Length; index++)
        {
            var value = coefficients[index];
            edges[index] = new CostTestEdge<int, decimal>(
                value.Key,
                value.Source,
                value.Target,
                value.Cost / 10m,
                value.HasCost,
                value.Kind,
                value.IsAdmitted);
        }

        return edges;
    }

    /// <summary>Declares mixed, undirected, parallel and self-loop facts with their original identities.</summary>
    private static (CostTestEdge<int, long>[] Edges, GraphKind Kind) BuildOrientation(
        int scenario
    ) => scenario switch
    {
        0 => ([
            new CostTestEdge<int, long>(1, 0, 1, 2, Kind: EdgeKind.Undirected),
            new CostTestEdge<int, long>(2, 1, 2, 1),
            new CostTestEdge<int, long>(3, 0, 2, 9),
        ], GraphKind.Mixed),
        1 => ([
            new CostTestEdge<int, long>(1, 0, 1, -1, Kind: EdgeKind.Undirected),
            new CostTestEdge<int, long>(2, 1, 2, 2, Kind: EdgeKind.Undirected),
        ], GraphKind.Undirected),
        2 => ([
            new CostTestEdge<int, long>(10, 0, 1, 4), new CostTestEdge<int, long>(11, 0, 1, 1),
            new CostTestEdge<int, long>(12, 1, 2, 2), new CostTestEdge<int, long>(13, 0, 2, 3),
        ], GraphKind.Directed),
        3 => ([
            new CostTestEdge<int, long>(1, 0, 1, 0), new CostTestEdge<int, long>(2, 1, 1, -1),
            new CostTestEdge<int, long>(3, 1, 2, 1),
        ], GraphKind.Directed),
        4 => ([
            new CostTestEdge<int, long>(1, 0, 2, 7), new CostTestEdge<int, long>(2, 1, 1, -1),
        ], GraphKind.Directed),
        5 => ([
            new CostTestEdge<int, long>(1, 0, 1, 5), new CostTestEdge<int, long>(2, 1, 0, 1),
            new CostTestEdge<int, long>(3, 1, 2, -2),
        ], GraphKind.Directed),
        6 => ([
            new CostTestEdge<int, long>(1, 0, 1, 2, Kind: EdgeKind.Undirected),
            new CostTestEdge<int, long>(2, 1, 1, -1, Kind: EdgeKind.Undirected),
            new CostTestEdge<int, long>(3, 1, 2, 1, Kind: EdgeKind.Undirected),
        ], GraphKind.Undirected),
        _ => ([
            new CostTestEdge<int, long>(1, 0, 1, 0, Kind: EdgeKind.Undirected), new CostTestEdge<int, long>(2, 0, 2, 1),
            new CostTestEdge<int, long>(3, 1, 2, 1),
        ], GraphKind.Mixed),
    };

    /// <summary>Classifies cycles independently, then enumerates simple paths without relaxation rounds.</summary>
    private static Expected Enumerate(
        IReadOnlyList<CostTestEdge<int, long>> edges,
        int source,
        int target,
        GraphTraversalDirection direction
    )
    {
        var arcs = Expand(edges, direction);
        var reachable = new bool[3, 3];

        for (var node = 0; node < 3; node++)
        {
            reachable[node, node] = true;
        }

        // WHY: Read indexed arcs directly while initializing the independent reachability matrix.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < arcs.Count; index++)
        {
            reachable[arcs[index].From, arcs[index].To] = true;
        }

        for (var middle = 0; middle < 3; middle++)
        {
            for (var from = 0; from < 3; from++)
            {
                for (var to = 0; to < 3; to++)
                {
                    reachable[from, to] |= reachable[from, middle] && reachable[middle, to];
                }
            }
        }

        if (!reachable[source, target])
        {
            return new Expected(ExpectedOutcome.NoRoute, BigInteger.Zero, 0);
        }

        for (var origin = 0; origin < 3; origin++)
        {
            if (reachable[source, origin]
                && reachable[origin, target]
                && HasNegativeSimpleCycle(arcs, origin, origin, 1 << origin, BigInteger.Zero))
            {
                return new Expected(ExpectedOutcome.NoFiniteMinimum, BigInteger.Zero, 0);
            }
        }

        Expected? best = null;
        EnumerateSimplePaths(
            arcs,
            source,
            target,
            1 << source,
            BigInteger.Zero,
            0,
            ref best);

        return best ?? throw new InvalidOperationException("Independent closure and path enumeration disagree.");
    }

    /// <summary>Expands only the declared original relation and requested direction, retaining edge identity.</summary>
    private static List<OracleArc> Expand(
        IReadOnlyList<CostTestEdge<int, long>> edges,
        GraphTraversalDirection direction
    )
    {
        List<OracleArc> arcs = [];

        // WHY: Expand indexed original edges in order into the independent directed arc model.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];

            if (edge.Kind is EdgeKind.Undirected)
            {
                arcs.Add(new OracleArc(edge.Key, edge.Source, edge.Target, edge.Cost, false));

                if (edge.Source != edge.Target)
                {
                    arcs.Add(new OracleArc(edge.Key, edge.Target, edge.Source, edge.Cost, true));
                }
            }
            else if (direction is GraphTraversalDirection.Forward)
            {
                arcs.Add(new OracleArc(edge.Key, edge.Source, edge.Target, edge.Cost, false));
            }
            else
            {
                arcs.Add(new OracleArc(edge.Key, edge.Target, edge.Source, edge.Cost, true));
            }
        }

        return arcs;
    }

    /// <summary>Enumerates simple directed cycles; an undirected return may reuse its original edge.</summary>
    private static bool HasNegativeSimpleCycle(
        IReadOnlyList<OracleArc> arcs,
        int origin,
        int current,
        int visited,
        BigInteger cost
    )
    {
        // WHY: Scan indexed arcs with the current path mask while searching for a simple negative cycle.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < arcs.Count; index++)
        {
            var arc = arcs[index];

            if (arc.From != current)
            {
                continue;
            }

            var nextCost = cost + arc.Cost;

            if (arc.To == origin)
            {
                if (nextCost.Sign < 0)
                {
                    return true;
                }
            }
            else if ((visited & (1 << arc.To)) == 0
                && HasNegativeSimpleCycle(arcs, origin, arc.To, visited | (1 << arc.To), nextCost))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Enumerates simple paths after negative-cycle classification, including the empty self route.</summary>
    private static void EnumerateSimplePaths(
        IReadOnlyList<OracleArc> arcs,
        int current,
        int target,
        int visited,
        BigInteger cost,
        int hops,
        ref Expected? best
    )
    {
        if (current == target)
        {
            if (best is not { } old
                || cost < old.Cost
                || (cost == old.Cost && hops < old.Hops))
            {
                best = new Expected(ExpectedOutcome.Found, cost, hops);
            }

            // WHY: Relevant negative cycles were classified separately. A nonnegative closed continuation
            // cannot improve exact cost and hop count, so simple target-ending paths suffice.
            return;
        }

        // WHY: Scan indexed arcs with branch-local visit state while enumerating independent simple paths.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < arcs.Count; index++)
        {
            var arc = arcs[index];

            if (arc.From == current
                && (visited & (1 << arc.To)) == 0)
            {
                EnumerateSimplePaths(
                    arcs,
                    arc.To,
                    target,
                    visited | (1 << arc.To),
                    cost + arc.Cost,
                    hops + 1,
                    ref best);
            }
        }
    }
}
