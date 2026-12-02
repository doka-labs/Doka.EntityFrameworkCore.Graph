namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Fact]
    public void Dispose_FailedPartial_RoundCopyPreservesCompletedInputAndReleasesEveryActualMapOwner()
    {
        // Arrange
        var marker = new IOException("controlled partial round copy");
        var comparer = new ThrowOnHashComparer(marker);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<string, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer);

        var source = state.Seed("A", false);
        state.BeginRound();
        var edge = new GraphCostArc<string, int, long>(
            "B",
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        var child = state.Improve(source, in edge, ExactInteger.From(10), false);
        state.CompleteRound();
        comparer.Arm(2);

        // Act
        var error = Record.Exception(state.BeginRound);
        var retained = execution.RetainedRecords;
        var inputCount = state.Current.Count;
        var completedChild = state.Current["B"];
        state.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(5, retained);
        Assert.Equal(2, inputCount);
        Assert.Equal(child, completedChild);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
