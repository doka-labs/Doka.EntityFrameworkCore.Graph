namespace Doka.Graph.Tests;

public sealed class GraphLabelReferenceMapTests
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

    [Fact]
    public void CaptureClear_Clear_ContinuesAfterAStaleAliasFaultAndPreservesItsIndependentPrimary()
    {
        // Arrange
        var execution = CreateScope(4);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var first = Create(arena, 1);
        var second = Create(arena, 2);
        map.Put(1, first);
        map.Put(2, second);
        arena.CaptureRelease(first, null);
        arena.CaptureRelease(second, null);

        // WHY: Deliberately releasing an alias owned by the map injects a stale-owner fault without padded counters.
        arena.CaptureRelease(first, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureClear(primary);

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var secondRetired = Record.Exception(() => { _ = arena.Borrow(second); });

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, errors);
        Assert.Contains(errors, failure => failure is InvalidOperationException);
        Assert.True(map.CleanupFailed);
        Assert.IsType<InvalidOperationException>(secondRetired);
        Assert.Empty(map);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureClear_Clear_CanRepublishWhileDisposeRejectsNewOwnershipBeforeAcquisition()
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var label = Create(arena, 1);
        map.Put(1, label);

        // Act
        var clear = map.CaptureClear(null);
        map.Put(2, label);
        var republished = map[2];
        map.Dispose();
        map.Dispose();
        var error = Record.Exception(() => map.Put(3, label));
        var retained = execution.RetainedRecords;
        arena.CaptureRelease(label, null);

        // Assert
        Assert.Null(clear);
        Assert.Equal(label, republished);
        Assert.IsType<ObjectDisposedException>(error);
        Assert.Equal(1, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GraphLabelReferenceMap_MapAndParentCleanup_DoNotCheckpointTheCanceledOperation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellation.Token);

        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var parent = Create(arena, 1);
        var reservation = arena.Reserve(parent);
        var child = arena.Commit(in reservation, new Payload(2));
        arena.CaptureRelease(parent, null);
        map.Put(2, child);
        arena.CaptureRelease(child, null);
        cancellation.Cancel();

        // Act
        var error = Record.Exception(map.Dispose);

        // Assert
        Assert.Null(error);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaptureRemove_AbsentOrMismatchedRetirement_PreservesTheCurrentEntryAndPrimary(
        bool absent
    )
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var current = Create(arena, 1);
        var other = Create(arena, 2);
        map.Put(1, current);
        var primary = new IOException("preserved primary");

        // Act
        var error = map.CaptureRemove(
            absent
                ? 2
                : 1,
            other,
            primary);

        var retained = execution.RetainedRecords;
        var published = map[1];
        arena.CaptureRelease(current, null);
        arena.CaptureRelease(other, null);

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(current, published);
        Assert.Equal(3, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_OldExpectedIndex_CannotRemoveItsPublishedReplacement()
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var old = Create(arena, 1);
        map.Put(1, old);
        var replacement = Create(arena, 2);
        map.Put(1, replacement);

        // Act
        var error = map.CaptureRemove(1, old, null);
        var published = map[1];
        var oldValue = arena.Borrow(old)
            .Value;

        arena.CaptureRelease(old, null);
        arena.CaptureRelease(replacement, null);

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Null(error);
        Assert.Equal(replacement, published);
        Assert.Equal(1, oldValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CaptureRemove_ComparerFailureAtEitherRetirementLookup_PreservesTheEntryAliasAndCount(
        int phase
    )
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("controlled removal comparer");
        var comparer = new PublicationComparer(marker);
        using var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var index = Create(arena, 1);
        map.Put("node", index);
        arena.CaptureRelease(index, null);
        comparer.Arm(phase);

        // Act
        var error = map.CaptureRemove("node", index, null);
        var retained = execution.RetainedRecords;
        var published = map["node"];
        var value = arena.Borrow(published)
            .Value;

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(index, published);
        Assert.Equal(1, value);
        Assert.Equal(2, retained);
        Assert.False(map.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_SuccessfulRetirement_DropsOnlyItsMapOwnerWhileTheChildKeepsItsOriginalParent()
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var parent = Create(arena, 1);
        map.Put(1, parent);
        var ticket = arena.Reserve(parent);
        var child = arena.Commit(in ticket, new Payload(2));
        arena.CaptureRelease(parent, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureRemove(1, parent, primary);
        var retained = execution.RetainedRecords;
        var predecessorValue = arena.Borrow(arena.Parent(child))
            .Value;

        var duplicate = map.CaptureRemove(1, parent, null);
        arena.CaptureRelease(child, null);

        // Assert
        Assert.Same(primary, error);
        Assert.Null(duplicate);
        Assert.Empty(map);
        Assert.Equal(2, retained);
        Assert.Equal(1, predecessorValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_Removal_StillReleasesItsMapRecordAfterAnIndependentStaleAliasCleanupFailure()
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var index = Create(arena, 1);
        map.Put(1, index);
        arena.CaptureRelease(index, null);

        // WHY: Inject a stale map alias by releasing its actual label, without changing the counter directly.
        arena.CaptureRelease(index, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureRemove(1, index, primary);

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, errors);
        Assert.Contains(errors, failure => failure is InvalidOperationException);
        Assert.True(map.CleanupFailed);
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

    private static GraphExecutionScope CreateScope(
        long maximum
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = maximum },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static int Create(
        GraphSearchLabelArena<Payload> arena,
        int value
    )
    {
        var reservation = arena.Reserve();

        return arena.Commit(in reservation, new Payload(value));
    }

    private readonly record struct Payload(int Value);

    private readonly record struct Key(
        int Scope,
        string Local
    );

    private sealed class QualifiedComparer : IEqualityComparer<Key>
    {
        public bool Equals(
            Key first,
            Key second
        ) => first.Scope == second.Scope
            && StringComparer.OrdinalIgnoreCase.Equals(first.Local, second.Local);

        public int GetHashCode(
            Key key
        ) => key.Scope;
    }

    private sealed class PublicationComparer : IEqualityComparer<string>
    {
        private readonly Exception _failure;

        private int _at = -1;
        private int _calls;
        private Action? _observe;

        public PublicationComparer(
            Exception failure
        )
        {
            _failure = failure;
        }

        public bool Equals(
            string? first,
            string? second
        ) => StringComparer.Ordinal.Equals(first, second);

        public int GetHashCode(
            string value
        )
        {
            _calls++;

            if (_calls == _at)
            {
                _at = -1;

                if (_observe is { } observe)
                {
                    _observe = null;
                    observe();
                }
                else
                {
                    throw _failure;
                }
            }

            return StringComparer.Ordinal.GetHashCode(value);
        }

        internal void Arm(
            int relative
        ) => _at = _calls + relative;

        internal void Observe(
            int relative,
            Action observe
        )
        {
            _observe = observe;
            Arm(relative);
        }
    }
}
