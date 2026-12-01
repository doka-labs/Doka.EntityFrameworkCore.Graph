namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Fact]
    public void Improve_FailedMapReplacement_DoesNotLeakTheUnpublishedLabelReference()
    {
        // Arrange
        var marker = new InvalidOperationException("controlled publication failure");
        var comparer = new ThrowOnHashComparer(marker);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<string, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer);

        var source = state.Seed("A", true);
        var first = new GraphCostArc<string, int, long>(
            "B",
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        state.Improve(source, in first, ExactInteger.From(10), true);
        var replacement = new GraphCostArc<string, int, long>(
            "B",
            2,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        Assert.True(state.TryCurrent("B", out var original));
        comparer.Arm(3);

        // Act
        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => state.Improve(source, in replacement, ExactInteger.From(1), true));
        var retained = execution.RetainedRecords;
        var current = state.Current["B"];
        var oldCost = state
            .Cost(current)
            .ToInt64();

        state.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(original, current);
        Assert.Equal(10, oldCost);
        Assert.Equal(6, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
