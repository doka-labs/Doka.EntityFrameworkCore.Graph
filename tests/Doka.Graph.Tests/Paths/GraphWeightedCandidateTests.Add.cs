namespace Doka.Graph.Tests;

public sealed partial class GraphWeightedCandidateTests
{
    [Fact]
    public void Add_IndexedFrontier_HasOneOpenRecordPerNodeAndReplacesItsImmutableLabelAlias()
    {
        // Arrange
        var heap = new GraphIndexedFrontier<int, int>(EqualityComparer<int>.Default, Comparer<int>.Default);
        List<(int Previous, int Count)> outcomes = [];
        List<int> popped = [];

        // Act
        outcomes.Add((heap.Put(1, 10, 100), heap.Count));
        outcomes.Add((heap.Put(2, 20, 80), heap.Count));
        outcomes.Add((heap.Put(3, 30, 60), heap.Count));
        outcomes.Add((heap.Put(1, 11, 50), heap.Count));
        outcomes.Add((heap.Put(2, 21, 40), heap.Count));
        outcomes.Add((heap.Put(2, 22, 30), heap.Count));

        while (heap.TryPop(out var label))
        {
            popped.Add(label);
        }

        // Assert
        Assert.Equal(
            new[]
            {
                (-1, 1),
                (-1, 2),
                (-1, 3),
                (10, 3),
                (20, 3),
                (21, 3),
            },
            outcomes);

        Assert.Equal(s_expectedEdgeKeysTwentyTwoElevenThirty, popped);
        Assert.Equal(0, heap.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_WorklistComparerFailure_PreservesThePrimaryAndRetiresOnlyItsOwnRecords(
        bool duringAdd
    )
    {
        // Arrange
        var comparer = new PersistentWorklistComparer();
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(3);
        var work = new GraphWorklistCostSearch.Worklist<int>(execution, comparer);
        work.Add(1);
        work.Add(2);
        comparer.FailAfterSuccessfulHashes = duringAdd
            ? 1
            : 0;

        // Act
        var failure = duringAdd
            ? Record.Exception(() => work.Add(3))
            : Record.Exception(() => work.TryTake(out _));

        var cleanup = Record.Exception(work.Dispose);
        var unrelated = execution.RetainedRecords;
        execution.Release(3);
        var measured = observations.Capture();

        // Assert
        Assert.Same(comparer.Failure, failure);
        Assert.Null(cleanup);
        Assert.Equal(3, unrelated);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
    }
}
