namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks public traversal against the actual configured and maintained adjacency relation.</summary>
public sealed partial class GraphAdjacencyIntegrationTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyIntegrationTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Exercises every explicit compact layout and simple or independently named edges.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Exercises absent activation and a same-length document drift despite an unchanged digest.</summary>
    public static TheoryData<string, string> InvalidCoverage
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "inactive");
                cases.Add(target.Alias, "document");
            }

            return cases;
        }
    }

    private static Task<bool> ReverseAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var directed = graph.WhereTraversalEdgeData<MaintenanceFixture.Original>(row => row.Kind == "D");
        var request = directed.CreateRequest(
            GraphStructuralOperation.Reachability,
            "second",
            "first",
            false,
            GraphTraversalDirection.Reverse);

        return request
            .Binding
            .ResolveExecutor()
            .ReachabilityAsync(request, cancellationToken);
    }

    private static async Task<(bool Forward, bool Backward, bool Blocked, bool Disconnected, int PathEdges)>
        ReadAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var forward = await graph.CanReachAsync("FIRST", "second", cancellationToken);
        var backward = await graph.CanReachAsync("second", "first", cancellationToken);
        var blocked = await graph
            .WhereTraversalEdgeData<MaintenanceFixture.Original>(row => row.Kind == "D")
            .CanReachAsync("second", "first", cancellationToken);

        var disconnected = await graph.CanReachAsync("first", "lonely", cancellationToken);
        var path = await graph
            .PathsBetween("first", "second")
            .ShortestAsync(cancellationToken);

        return (forward, backward, blocked, disconnected, path.Path?.Count ?? -1);
    }
}
