namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Fact]
    public void Put_QualifiedFullKeys_ShareOnlyTheirActualPayloadAliasAndKeepDifferentScopesSeparate()
    {
        // Arrange
        var execution = CreateScope(4);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var comparer = new QualifiedComparer();
        var map = new GraphLabelReferenceMap<Key, Payload>(arena, comparer);
        var first = Create(arena, 11);
        var second = Create(arena, 22);
        map.Put(new Key(1, "node"), first);
        map.Put(new Key(2, "node"), second);
        arena.CaptureRelease(first, null);
        arena.CaptureRelease(second, null);

        // Act
        map.Put(new Key(1, "NODE"), first);
        var retained = execution.RetainedRecords;
        var count = map.Count;
        var firstValue = arena.Borrow(map[new Key(1, "Node")])
            .Value;

        var secondValue = arena.Borrow(map[new Key(2, "Node")])
            .Value;

        map.Dispose();

        // Assert
        Assert.Same(comparer, map.Comparer);
        Assert.Equal(2, count);
        Assert.Equal(4, retained);
        Assert.Equal(11, firstValue);
        Assert.Equal(22, secondValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Put_ThrowingPublication_CompensatesOnlyTheUnpublishedOwner(
        bool replacement
    )
    {
        // Arrange
        var execution = CreateScope(4);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("controlled comparer publication");
        var comparer = new PublicationComparer(marker);
        var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var old = Create(arena, 10);
        map.Put("old", old);
        arena.CaptureRelease(old, null);
        var candidate = Create(arena, 20);
        comparer.Arm(2);

        // Act
        // WHY: Record.Exception completes this callback before map is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => map.Put(
            replacement
                ? "old"
                : "new",
            candidate));

        var retained = execution.RetainedRecords;
        var oldIndex = map["old"];
        var newPublished = map.ContainsKey("new");
        arena.CaptureRelease(candidate, null);
        map.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(old, oldIndex);
        Assert.False(newPublished);
        Assert.Equal(3, retained);
        Assert.False(map.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Put_Replacement_KeepsOldAndNewVersionsLiveThroughTheActualComparerPublication()
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var comparer = new PublicationComparer(new IOException("unused"));
        var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var old = Create(arena, 10);
        map.Put("node", old);
        arena.CaptureRelease(old, null);
        var candidate = Create(arena, 20);
        long? overlap = null;
        var oldDuringPublish = -1;
        var newDuringPublish = -1;
        comparer.Observe(
            2,
            () =>
            {
                overlap = execution.RetainedRecords;

                // WHY: The test comparer invokes and clears this hook during map.Put before the arena is disposed.
                // ReSharper disable once AccessToDisposedClosure
                oldDuringPublish = arena.Borrow(old)
                    .Value;

                // WHY: The test comparer invokes and clears this hook during map.Put before the arena is disposed.
                // ReSharper disable once AccessToDisposedClosure
                newDuringPublish = arena.Borrow(candidate)
                    .Value;
            });

        // Act
        map.Put("node", candidate);
        var retained = execution.RetainedRecords;
        var current = map["node"];

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var retired = Record.Exception(() => { _ = arena.Borrow(old); });
        arena.CaptureRelease(candidate, null);
        map.Dispose();

        // Assert
        Assert.Equal(3, overlap);
        Assert.Equal(10, oldDuringPublish);
        Assert.Equal(20, newDuringPublish);
        Assert.Equal(2, retained);
        Assert.Equal(candidate, current);
        Assert.IsType<InvalidOperationException>(retired);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Put_ANewEntryBudgetDenial_LeavesTheExistingLabelAndEmptyMapUnchanged()
    {
        // Arrange
        var execution = CreateScope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var label = Create(arena, 7);

        // Act
        // WHY: Record.Exception completes this callback before map is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => map.Put(7, label));
        var count = map.Count;
        var value = arena.Borrow(label)
            .Value;

        var retained = execution.RetainedRecords;
        map.Dispose();
        arena.CaptureRelease(label, null);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(0, count);
        Assert.Equal(7, value);
        Assert.Equal(1, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Put_InvalidLabel_CannotPublishAKeyAfterTheEntryWasReserved()
    {
        // Arrange
        var execution = CreateScope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);

        // Act
        // WHY: Record.Exception completes this callback before map is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => map.Put(7, 0));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(map);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Put_ObservedPublicationFailure_CompensatesItsExactEntryAndPayloadAliases(
        bool replacement
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("observed publication");
        var comparer = new PublicationComparer(marker);
        var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var old = Create(arena, 10);
        map.Put("old", old);
        arena.CaptureRelease(old, null);
        var candidate = Create(arena, 20);
        comparer.Arm(2);

        // Act
        // WHY: Record.Exception completes this callback before map is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => map.Put(
            replacement
                ? "old"
                : "new",
            candidate));

        var current = map["old"];
        var held = observations.Capture();
        arena.CaptureRelease(candidate, null);
        map.Dispose();
        arena.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(old, current);
        GraphExecutionObservationsTests.AssertLedger(
            held,
            3,
            replacement
                ? 3
                : 4);

        GraphExecutionObservationsTests.AssertLedger(
            final,
            0,
            replacement
                ? 3
                : 4);

        Assert.Equal(
            replacement
                ? 1
                : 2,
            final.Role(GraphRetainedRole.StateKeyEntry)
                .Acquired);

        Assert.Equal(
            final.Role(GraphRetainedRole.StateKeyEntry)
                .Acquired,
            final.Role(GraphRetainedRole.StateKeyEntry)
                .Released);

        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.Compensations));
        Assert.Equal(0, final.Work(GraphObservationMetric.MapReplacements));
        Assert.Equal(
            0,
            final.Capacity(GraphObservationStorage.StateKeyEntries)
                .Current);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
