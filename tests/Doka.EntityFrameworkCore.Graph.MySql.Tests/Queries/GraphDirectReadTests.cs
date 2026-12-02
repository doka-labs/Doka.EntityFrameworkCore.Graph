namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectReadTests
{
    private static readonly string[] s_expectedString0Off = ["0", "OFF"];

    private static readonly string[] s_expectedStringNativeEdgesNativeGraphsNativeNodes =
        ["NativeEdges", "NativeGraphs", "NativeNodes"];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphDirectReadTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string> SelectedTargets
    {
        get
        {
            var data = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias);
            }

            return data;
        }
    }

    public static TheoryData<string, long, long, bool> ReachabilityCases
    {
        get
        {
            var data = new TheoryData<string, long, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 1, 4, true);
                data.Add(target.Alias, 4, 1, false);
                data.Add(target.Alias, 1, 6, false);
                data.Add(target.Alias, 6, 6, true);
                data.Add(target.Alias, 1, 1, true);
                data.Add(target.Alias, 6, 1, false);
            }

            return data;
        }
    }

    public static TheoryData<string, long, long, int> ShortestPathCases
    {
        get
        {
            var data = new TheoryData<string, long, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 1, 4, 2);
                data.Add(target.Alias, 1, 5, 2);
                data.Add(target.Alias, 2, 5, 3);
                data.Add(target.Alias, 5, 4, 1);
                data.Add(target.Alias, 6, 6, 0);
                data.Add(target.Alias, 1, 6, -1);
            }

            return data;
        }
    }

    internal static IReadOnlyList<(long From, long To)> LiteralEdges { get; } = Array.AsReadOnly(
        new (long From, long To)[]
        {
            (1, 2),
            (2, 4),
            (1, 3),
            (3, 5),
            (5, 4),
            (5, 3),
            (2, 1),
            (4, 4),
        });

    internal static async Task SeedLiteralAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });

        foreach (var id in new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            })
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = id,
                    Enabled = id != 2,
                    Payload = "Unrelated node payload",
                });
        }

        var literalEdges = LiteralEdges;

        // WHY: Seed the read-only literal edge list in its declared fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var edgeIndex = 0; edgeIndex < literalEdges.Count; edgeIndex++)
        {
            var edge = literalEdges[edgeIndex];
            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = edge.From,
                    ToId = edge.To,
                    Enabled = edge != (1L, 2L),
                    Payload = "Unrelated edge payload",
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    internal static void AssertLiteralWitness(
        GraphPath<long, long, SimpleEdgeKey<long>> path,
        long source,
        long destination
    )
    {
        Assert.Equal(source, path.Start.Key);
        Assert.Equal(destination, path.End.Key);

        for (var index = 0; index < path.Count; index++)
        {
            var step = path[index];
            Assert.Equal(
                index == 0
                    ? source
                    : path[index - 1].To.Key,
                step.From.Key);

            Assert.Contains((step.From.Key, step.To.Key), LiteralEdges);
            Assert.Equal(7, step.Edge.Graph.Key);
            Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            Assert.False(step.IsReversed);
            Assert.Equal(new SimpleEdgeKey<long>(step.From.Key, step.To.Key, EdgeKind.Directed), step.Edge.Key);
        }
    }
}
