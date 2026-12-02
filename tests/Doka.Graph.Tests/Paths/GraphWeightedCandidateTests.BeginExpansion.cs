namespace Doka.Graph.Tests;

public sealed partial class GraphWeightedCandidateTests
{
    [Fact]
    public void BeginExpansion_IndexedOwner_RetiresEveryAliasWhenTheNativeComparerFailsDuringDequeue()
    {
        // Arrange
        var comparer = new FaultingNodeComparer();
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer,
            true);

        state.Seed(0, true);
        state.Seed(1, true);
        comparer.Armed = true;

        // Act
        var failure = Record.Exception(() => state.BeginExpansion(out _));
        var cleanup = Record.Exception(state.Dispose);
        var measured = observations.Capture();

        // Assert
        Assert.Same(comparer.Failure, failure);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
    }
}
