namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Fact]
    public void ContainsObservedIndex_ObservedIndexClassification_NeverInvokesTheQualifiedKeyComparer()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("next real key comparison");
        var comparer = new PublicationComparer(marker);
        var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var index = Create(arena, 1);
        map.Put("node", index);
        arena.CaptureRelease(index, null);
        comparer.Arm(1);

        // Act
        var found = map.ContainsObservedIndex(index);
        var view = map.Observe();

        // WHY: Record.Exception completes this callback before map is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var semanticLookup = Record.Exception(() => map.ContainsKey("node"));
        map.Dispose();
        arena.Dispose();
        var snapshot = observations.Capture();

        // Assert
        Assert.True(found);
        Assert.Equal(1, view.Entries);
        Assert.True(view.Capacity >= view.Entries);
        Assert.Same(marker, semanticLookup);
        Assert.Equal(1, snapshot.Work(GraphObservationMetric.ObservationMapEntriesScanned));
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, 2);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
