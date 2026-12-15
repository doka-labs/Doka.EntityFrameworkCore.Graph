namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks GA-059N through state replacement, surviving parent aliases and timed reconstruction.</summary>
    [Fact]
    public void Initial_AChild_KeepsItsExactOldPredecessorAfterABetterCurrentVersionIsPublished()
    {
        // Arrange
        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var execution = new GraphExecutionScope(s_observed, TestContext.Current.CancellationToken);
        using var state = UnreducedState(execution, request);
        var unbounded = new GraphJourneyTemporalRange(null, null);
        var graph = ReplacedPredecessorGraph();

        var start = Node("A");
        var aX = Facts(10, "X", 0);
        var xB = Facts(11, "B", 1);
        var bD = Facts(12, "D", 1);
        var aB = Facts(13, "B", 1);

        // Act
        var initial = state.Initial(start);
        var x = state.TryAdd(
            initial,
            in aX,
            0,
            0,
            0,
            0,
            1,
            unbounded);

        var old = state.TryAdd(
            x,
            in xB,
            0,
            1,
            0,
            0,
            2,
            unbounded);

        var child = state.TryAdd(
            old,
            in bD,
            1,
            2,
            0,
            0,
            3,
            unbounded);

        var cleanup = state.CaptureRelease(x, null);
        cleanup = state.CaptureRelease(old, cleanup);
        var replacement = state.TryAdd(
            initial,
            in aB,
            0,
            1,
            0,
            0,
            1,
            unbounded);

        var isOldCurrent = state.IsCurrent(old);
        var oldEdge = state.Borrow(old)
            .Edge;

        // WHY: Five labels survive, including replaced B through its child, alongside three current map entries.
        var beforeOutput = execution.RetainedRecords;
        var journey = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        var outputOverlap = execution.RetainedRecords;
        cleanup = state.CaptureRelease(replacement, cleanup);
        cleanup = state.CaptureRelease(child, cleanup);
        cleanup = state.CaptureRelease(initial, cleanup);

        // WHY: Release search-only state before measuring output-only retained records and separately releasing the
        // result journey charge.
        // ReSharper disable once DisposeOnUsingVariable
        state.Dispose();
        var outputOnly = execution.RetainedRecords;
        execution.Release(journey.Count);

        // Assert
        Assert.Null(cleanup);
        Assert.False(isOldCurrent);
        Assert.Equal(11, oldEdge);
        Assert.Equal(8, beforeOutput);
        Assert.Equal(11, outputOverlap);
        Assert.Equal(3, outputOnly);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(state.CleanupFailed);
        GraphJourneyWitnessOracle.AssertValid(graph, "A", "D", request, journey);
        Assert.Equal(3, journey.Count);
        Assert.Equal(10, journey[0].Edge.Key);
        Assert.Equal(11, journey[1].Edge.Key);
        Assert.Equal(12, journey[2].Edge.Key);
    }

    private static GraphJourneyStateStore<string, int> UnreducedState(
        GraphExecutionScope execution,
        GraphJourneyRequest request
    ) => new(
        execution,
        StringComparer.Ordinal,
        request,
        GraphJourneyReduction.None,
        false,
        new GraphJourneyDiagnostics());

    private static JourneyOracleGraph ReplacedPredecessorGraph() => CreateGraph(
        ["A", "X", "B", "D"],
        Edge(10, "A", "X", 0),
        Edge(11, "X", "B", 1),
        Edge(12, "B", "D", 1),
        Edge(13, "A", "B", 1));
}
