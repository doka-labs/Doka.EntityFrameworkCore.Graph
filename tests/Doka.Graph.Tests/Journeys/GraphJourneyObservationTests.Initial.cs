namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>DJO-13: a real component history exposes a noncurrent ancestor without another payload owner.</summary>
    [Fact]
    public void Initial_PublishedSubset_FindsRealNoncurrentPredecessorWithoutDuplicatingPayload()
    {
        // Arrange
        var diagnostics = Observed();
        var execution = new GraphExecutionScope(
            Measured(),
            observations: diagnostics.Observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var comparer = new CountingComparer();
        var state = new GraphJourneyStateStore<string, int>(
            execution,
            comparer,
            Exact(),
            GraphJourneyReduction.None,
            false,
            diagnostics);

        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("A"), new JourneyOracleNode("X"), new JourneyOracleNode("B"),
                new JourneyOracleNode("D"),
            ],
            [
                LiteralEdge(10, "A", "X", 0, 0), LiteralEdge(11, "X", "B", 0, 1),
                LiteralEdge(12, "B", "D", 1, 2), LiteralEdge(13, "A", "B", 0, 1),
            ]);

        // Act
        var initial = state.Initial(Node("A"));
        var x = AddLiteral(state, initial, "X", 10, 0, 0);
        var old = AddLiteral(state, x, "B", 11, 0, 1);
        var child = AddLiteral(state, old, "D", 12, 1, 2);
        GraphReadCleanup.Throw(state.CaptureRelease(x, null));
        GraphReadCleanup.Throw(state.CaptureRelease(old, null));
        var replacement = AddLiteral(state, initial, "B", 13, 0, 1);
        var before = diagnostics.Observations!.Capture();
        var comparerBefore = comparer.Calls;
        state.ObserveOwnership(GraphJourneyOwnershipBoundary.Published);
        var comparerAfter = comparer.Calls;
        var subset = diagnostics.LastOwnership;
        var observed = diagnostics.Observations.Capture();
        var journey = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        var original = state.Borrow(state.Parent(child))
            .Edge;

        var cleanup = state.CaptureRelease(replacement, null);
        cleanup = state.CaptureRelease(child, cleanup);
        cleanup = state.CaptureRelease(initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        // WHY: The caller now owns the completed output; only its real query reservation transfers.
        cleanup = GraphReadCleanup.Release(execution, journey.Count, cleanup, GraphRetainedRole.TimedOutputStep);
        var final = diagnostics.Observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Null(cleanup);
        Assert.Equal(comparerBefore, comparerAfter);
        Assert.Equal(GraphJourneyOwnershipBoundary.Published, subset.Boundary);
        Assert.Equal(5, subset.LivePayloads);
        Assert.Equal(3, subset.CurrentPayloads);
        Assert.Equal(1, subset.InitialPayloads);
        Assert.Equal(1, subset.NoncurrentPayloads);
        Assert.Equal(0, subset.PendingPayloads);
        Assert.Equal(3, subset.MaximumParentDepth);
        Assert.Equal(
            before.Role(GraphRetainedRole.LabelPayload)
                .Acquired,
            observed.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        Assert.Equal(before.ObservedRetained, observed.ObservedRetained);
        Assert.Equal(1, diagnostics.MaximumNoncurrentOwnership.NoncurrentPayloads);
        Assert.Equal(11, original);
        Assert.Equal(11, journey[1].Edge.Key);
        GraphJourneyWitnessOracle.AssertValid(graph, "A", "D", Exact(), journey);
        Write("DJO-13 component", final, execution);
    }
}
