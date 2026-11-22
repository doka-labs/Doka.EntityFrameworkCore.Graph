namespace Doka.Graph.Tests;

/// <summary>Checks maintained support answers against an independent transitive-closure oracle.</summary>
public sealed class DynamicReachabilityStudyTests
{
    private readonly ITestOutputHelper _output;

    public DynamicReachabilityStudyTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Every strategy receives the same seeded mutations, including original-specific deletion.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Order_DynamicMutations_PreserveAllPairsAndCompleteSets(
        int strategy
    )
    {
        // Arrange
        var graph = new StudyGraph();

        for (var node = 0; node < 12; node++)
        {
            graph.AddNode(node);
        }

        var index = new StudyReachabilityIndex(graph, (StudyReachabilityStrategy)strategy, [0, 3]);
        var random = new Random(StudyReachabilityIndex.Seed);
        var states = new List<(bool[] Actual, bool[] Expected)>();
        long nextId = 1;

        // Act
        for (var step = 0; step < 160; step++)
        {
            if (step % 3 == 2
                && graph.Edges.Count != 0)
            {
                var keys = graph
                    .Edges
                    .Keys
                    .Order()
                    .ToArray();

                index.Delete(keys[random.Next(keys.Length)]);
            }
            else
            {
                index.Insert(new StudyEdge(nextId++, random.Next(12), random.Next(12)));
            }

            states.Add((AllPairs(index, 12), Closure(graph, 12)));
        }

        // Assert
        Assert.All(states, state => Assert.Equal(state.Expected, state.Actual));
        Assert.Equal(
            12,
            index.Reached(0)
                .Length
            + Enumerable
                .Range(0, 12)
                .Count(node => !index.Reachable(0, node)));

        Assert.Equal(
            12,
            index.Reached(0, true)
                .Length
            + Enumerable
                .Range(0, 12)
                .Count(node => !index.Reachable(node, 0)));
    }

    /// <summary>Deleting one original leaves an alternative parallel edge usable.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Remove_Si_RepairsTreeEdgeUsingParallelOrAlternativePath(
        bool reverse
    )
    {
        // Arrange
        var graph = new StudyGraph();

        for (var node = 0; node < 32; node++)
        {
            graph.AddNode(node);
        }

        graph.Add(new StudyEdge(1, 0, 1));
        graph.Add(new StudyEdge(2, 0, 1));
        graph.Add(new StudyEdge(3, 1, 2));
        graph.Add(new StudyEdge(4, 0, 3));
        graph.Add(new StudyEdge(5, 3, 2));
        var source = reverse
            ? 2L
            : 0L;

        var tree = new StudyIncrementalSource(graph, source, reverse);

        // Act
        var removed = graph.Remove(
            reverse
                ? 3
                : 1);

        tree.Delete(removed);
        var actual = graph
            .Nodes
            .Where(tree.Contains)
            .Order()
            .ToArray();

        // Assert
        Assert.Equal(
            graph
                .Reach(source, reverse)
                .Order(),
            actual);

        Assert.Equal(1, tree.Repairs);
        Assert.Equal(1, tree.Rebuilds);
    }

    /// <summary>Support removal invalidates its tree and preserves an isolated replacement lifecycle.</summary>
    [Fact]
    public void RemoveNode_RemovingAndReintroducingNodeDiscardsOld_SupportState()
    {
        // Arrange
        var graph = new StudyGraph();
        graph.Add(new StudyEdge(1, 0, 1));
        graph.Add(new StudyEdge(2, 1, 2));
        var index = new StudyReachabilityIndex(graph, StudyReachabilityStrategy.TargetedClosure, [1]);

        // Act
        index.RemoveNode(1);
        index.Insert(new StudyEdge(3, 1, 3));
        var old = index.Reachable(0, 2);
        var current = index.Reachable(1, 3);

        // Assert
        Assert.False(old);
        Assert.True(current);
        Assert.Equal(new long[] { 1, 3 }, index.Reached(1));
    }

    /// <summary>Reports complete owned counts for named topology and update workloads without timing gates.</summary>
    [Theory]
    [InlineData("chain")]
    [InlineData("diamonds")]
    [InlineData("layers")]
    [InlineData("scc")]
    public void AddNode_NamedWorkloads_MatchIndependentClosureThroughSplitsAndParallelDeletion(
        string shape
    )
    {
        // Arrange
        var results = new List<(bool[] Actual, bool[] Expected)>();
        var reports = new List<string>();

        // Act
        for (var strategy = 0; strategy < 5; strategy++)
        {
            var graph = new StudyGraph();

            for (var node = 0; node < 24; node++)
            {
                graph.AddNode(node);
            }

            long identity = 1;

            for (var node = 0; node < 16; node++)
            {
                graph.Add(new StudyEdge(identity++, node, node + 1));

                if (shape is "diamonds" or "layers"
                    && node + 2 <= 16)
                {
                    graph.Add(new StudyEdge(identity++, node, node + 2));
                }

                if (shape is "layers"
                    && node + 4 <= 16)
                {
                    graph.Add(new StudyEdge(identity++, node, node + 4));
                }

                if (shape is "scc")
                {
                    graph.Add(new StudyEdge(identity++, node + 1, node));
                }
            }

            var index = new StudyReachabilityIndex(graph, (StudyReachabilityStrategy)strategy, [0, 8]);
            results.Add((AllPairs(index, 24), Closure(graph, 24)));
            index.Insert(new StudyEdge(identity++, 0, 1));
            index.Delete(1);
            results.Add((AllPairs(index, 24), Closure(graph, 24)));
            index.Delete(identity - 1);
            results.Add((AllPairs(index, 24), Closure(graph, 24)));
            reports.Add(
                $"shape={shape};strategy={(StudyReachabilityStrategy)strategy};seed=1729;"
                + $"nodes={graph.NodeCount};originals={graph.Edges.Count};originalCopies=1;"
                + $"adjacencyCopies=2;trees={index.TreeCount};parents={index.RetainedParentEntries};"
                + $"reached={index.RetainedReachableEntries};siRepairs={index.Repairs};"
                + $"siRebuilds={index.Rebuilds};support={index.SupportDecisions};fallback={index.ResidualSearches}");
        }

        // Assert
        Assert.All(results, result => Assert.Equal(result.Expected, result.Actual));

        // WHY: Emit the already collected stable diagnostic list without another sequence adapter.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < reports.Count; index++)
        {
            _output.WriteLine(reports[index]);
        }
    }

    private static bool[] AllPairs(
        StudyReachabilityIndex index,
        int count
    )
    {
        var result = new bool[count * count];

        for (var from = 0; from < count; from++)
        {
            for (var to = 0; to < count; to++)
            {
                result[from * count + to] = index.Reachable(from, to);
            }
        }

        return result;
    }

    private static bool[] Closure(
        StudyGraph graph,
        int count
    )
    {
        var result = new bool[count * count];

        for (var node = 0; node < count; node++)
        {
            result[node * count + node] = true;
        }

        foreach (var edge in graph.Edges.Values)
        {
            result[(int)edge.From * count + (int)edge.To] = true;
        }

        // WHY: Floyd-Warshall is an independent oracle, not another call through the candidate's BFS.
        for (var via = 0; via < count; via++)
        {
            for (var from = 0; from < count; from++)
            {
                for (var to = 0; to < count; to++)
                {
                    result[from * count + to] |= result[from * count + via] && result[via * count + to];
                }
            }
        }

        return result;
    }
}
