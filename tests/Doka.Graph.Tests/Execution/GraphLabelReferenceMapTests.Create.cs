namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Fact]
    public void Create_ObservedReplacementAndRemoval_ClassifyTheOldParentWithoutAnotherWitnessRegistry()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);

        // Act
        var old = Create(arena, 10);
        map.Put(1, old);
        var ticket = arena.Reserve(old);
        var child = arena.Commit(in ticket, new Payload(20));
        map.Put(2, child);
        arena.CaptureRelease(old, null);
        arena.CaptureRelease(child, null);
        var replacement = Create(arena, 30);
        map.Put(1, replacement);
        arena.CaptureRelease(replacement, null);
        var summary = arena.Observe();
        var current = map.Observe();
        var oldIsCurrent = map.ContainsObservedIndex(old);
        var childIsCurrent = map.ContainsObservedIndex(child);
        var replacementIsCurrent = map.ContainsObservedIndex(replacement);
        var removal = map.CaptureRemove(1, replacement, null);
        var retainedOldValue = arena.Borrow(arena.Parent(child))
            .Value;

        map.Dispose();
        arena.Dispose();
        var snapshot = observations.Capture();

        // Assert
        Assert.Equal(3, summary.LivePayloads);
        Assert.Equal(2, current.Entries);
        Assert.False(oldIsCurrent);
        Assert.True(childIsCurrent);
        Assert.True(replacementIsCurrent);
        Assert.Equal(10, retainedOldValue);
        Assert.Null(removal);
        Assert.Equal(1, snapshot.Work(GraphObservationMetric.MapReplacements));
        Assert.Equal(1, snapshot.Work(GraphObservationMetric.MapRemovals));
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, 5);
        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
