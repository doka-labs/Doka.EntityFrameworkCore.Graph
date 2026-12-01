namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Fact]
    public void Create_AChildWitness_RetainsTheOldParentVersionAfterTheCurrentParentWasReplaced()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        var start = state.Seed(0, false);
        state.BeginRound();
        var oldParentEdge = new GraphCostArc<int, int, long>(
            1,
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        var otherEdge = new GraphCostArc<int, int, long>(
            2,
            2,
            EdgeKind.Directed,
            0,
            true,
            false,
            true,
            true,
            false);

        var oldParent = state.Improve(start, in oldParentEdge, ExactInteger.From(10), false);
        var other = state.Improve(start, in otherEdge, ExactInteger.From(0), false);
        state.CompleteRound();
        state.BeginRound();
        var childEdge = new GraphCostArc<int, int, long>(
            3,
            3,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        var replacementEdge = new GraphCostArc<int, int, long>(
            1,
            4,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        var child = state.Improve(oldParent, in childEdge, ExactInteger.From(1), false);
        var replacement = state.Improve(other, in replacementEdge, ExactInteger.From(1), false);
        state.CompleteRound();
        var oldPathCost = state
            .Cost(child)
            .ToInt64();

        var currentParentCost = state
            .Cost(replacement)
            .ToInt64();

        // Act
        var path = GraphPathReconstruction.Create(new GraphReference<string>("fixture"), state, child, execution);
        state.Dispose();
        execution.Release(path.Count);

        // Assert
        Assert.Equal(11, oldPathCost);
        Assert.Equal(1, currentParentCost);
        Assert.Equal(2, path.Count);
        Assert.Equal(1, path[0].Edge.Key);
        Assert.Equal(3, path[1].Edge.Key);
        Assert.Equal(0, path.Start.Key);
        Assert.Equal(3, path.End.Key);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
