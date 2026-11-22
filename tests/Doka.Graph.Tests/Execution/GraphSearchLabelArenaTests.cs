namespace Doka.Graph.Tests;

public sealed class GraphSearchLabelArenaTests
{
    [Fact]
    public void Reserve_DeniedReservation_PrecedesCompletePayloadConstruction()
    {
        // Arrange
        var execution = Scope(0);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var constructed = false;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this callback before arena is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var reservation = arena.Reserve();
            constructed = true;

            // WHY: Record.Exception completes this callback before arena is disposed.
            // ReSharper disable once AccessToDisposedClosure
            arena.Commit(in reservation, new Payload("denied"));
        });

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.False(constructed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Reserve_OverlappingReservation_IsRejectedBeforeAcquiringAnotherRecord()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var reservation = arena.Reserve();

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => arena.Reserve());
        var retained = execution.RetainedRecords;
        var index = arena.Commit(in reservation, new Payload("only"));
        var value = arena.Borrow(index)
            .Value;

        var cleanup = arena.CaptureRelease(index, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, retained);
        Assert.Equal("only", value);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Commit_ForeignTickets_CannotConsumeTheOtherArenasPendingOwner(
        bool commit
    )
    {
        // Arrange
        var firstScope = Scope(1);
        var secondScope = Scope(1);
        using var first = new GraphSearchLabelArena<Payload>(firstScope);
        using var second = new GraphSearchLabelArena<Payload>(secondScope);
        var firstTicket = first.Reserve();
        var secondTicket = second.Reserve();

        // Act
        var error = Record.Exception(() =>
        {
            if (commit)
            {
                // WHY: Record.Exception completes this callback before second is disposed.
                // ReSharper disable once AccessToDisposedClosure
                second.Commit(in firstTicket, new Payload("foreign"));
            }
            else
            {
                // WHY: Record.Exception completes this callback before second is disposed.
                // ReSharper disable once AccessToDisposedClosure
                second.Cancel(in firstTicket, null);
            }
        });

        var firstIndex = first.Commit(in firstTicket, new Payload("first"));
        var secondIndex = second.Commit(in secondTicket, new Payload("second"));
        first.CaptureRelease(firstIndex, null);
        second.CaptureRelease(secondIndex, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, firstScope.RetainedRecords);
        Assert.Equal(0, secondScope.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Commit_ConsumedTickets_CannotCommitOrCancelANewerIssuance(
        bool previouslyCommitted
    )
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var old = arena.Reserve();

        if (previouslyCommitted)
        {
            var index = arena.Commit(in old, new Payload("old"));
            arena.CaptureRelease(index, null);
        }
        else
        {
            arena.Cancel(in old, null);
        }

        var current = arena.Reserve();

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var commit = Record.Exception(() => arena.Commit(in old, new Payload("stale")));

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var cancel = Record.Exception(() => arena.Cancel(in old, null));
        var retained = execution.RetainedRecords;
        var live = arena.Commit(in current, new Payload("current"));
        var value = arena.Borrow(live)
            .Value;

        arena.CaptureRelease(live, null);

        // Assert
        Assert.IsType<InvalidOperationException>(commit);
        Assert.IsType<InvalidOperationException>(cancel);
        Assert.Equal(1, retained);
        Assert.Equal("current", value);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Commit_PendingParentReference_SurvivesItsCallersReleaseAndTransfersIntoTheChild()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var reservation = arena.Reserve(parent);
        arena.CaptureRelease(parent, null);

        // Act
        var child = arena.Commit(in reservation, new Payload("child"));
        var predecessor = arena.Parent(child);
        var oldValue = arena.Borrow(predecessor)
            .Value;

        var retained = execution.RetainedRecords;
        var cleanup = arena.CaptureRelease(child, null);

        // Assert
        Assert.Equal(parent, predecessor);
        Assert.Equal("parent", oldValue);
        Assert.Equal(2, retained);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Commit_FailedConstruction_CompensatesParentAndPayloadAndPreservesTheOriginalObject()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var reservation = arena.Reserve(parent);
        arena.CaptureRelease(parent, null);
        var marker = new IOException("controlled payload construction");
        Exception? error = null;

        // Act
        try
        {
            arena.Commit(in reservation, Construct(marker));
        }
        catch (Exception primary)
        {
            error = arena.Cancel(in reservation, primary);
        }

        var reused = Create(arena, "reused");
        arena.CaptureRelease(reused, null);

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(parent, reused);
        Assert.False(arena.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Reserve_InvalidParent_CompensatesTheAcquiredReservationAndLeavesTheArenaUsable()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => arena.Reserve(0));
        var retained = execution.RetainedRecords;
        var index = Create(arena, "valid");
        arena.CaptureRelease(index, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, retained);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(arena.CleanupFailed);
    }

    [Fact]
    public void CaptureRelease_RetiredSlots_RejectBorrowAndReuseOnlyAfterTheLastIndependentAliasReleases()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var first = Create(arena, "first");
        arena.AddReference(first);
        arena.CaptureRelease(first, null);
        var second = Create(arena, "second");
        var firstValue = arena.Borrow(first)
            .Value;

        // Act
        arena.CaptureRelease(first, null);

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var retired = Record.Exception(() => { _ = arena.Borrow(first); });
        var reused = Create(arena, "replacement");
        var newValue = arena.Borrow(reused)
            .Value;

        arena.CaptureRelease(second, null);
        arena.CaptureRelease(reused, null);

        // Assert
        Assert.NotEqual(first, second);
        Assert.Equal("first", firstValue);
        Assert.IsType<InvalidOperationException>(retired);
        Assert.Equal(first, reused);
        Assert.Equal("replacement", newValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRelease_DeepParentRetirement_IsIterativeAndReturnsEveryActualLiveRecord()
    {
        // Arrange
        const int depth = 100_000;
        var execution = Scope(depth);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var leaf = Create(arena, "root");

        for (var index = 1; index < depth; index++)
        {
            var child = Create(arena, "child", leaf);
            arena.CaptureRelease(leaf, null);
            leaf = child;
        }

        var retained = execution.RetainedRecords;

        // Act
        var cleanup = arena.CaptureRelease(leaf, null);

        // Assert
        Assert.Equal(depth, retained);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Throw_PendingCompensationAndDisposal_ReleaseOwnersAfterCancellationOrElapsedExhaustion(
        bool elapsed,
        bool compensate
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var clock = new TestClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 3,
                MaxElapsedTime = elapsed
                    ? TimeSpan.FromTicks(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var pending = arena.Reserve(parent);

        if (elapsed)
        {
            clock.Ticks = 1;
        }
        else
        {
            cancellation.Cancel();
        }

        // Act
        var error = Record.Exception(() =>
        {
            if (compensate)
            {
                // WHY: Record.Exception runs this cleanup inline; no callback escapes the arena-owning test scope.
                // ReSharper disable once AccessToDisposedClosure
                GraphReadCleanup.Throw(arena.Cancel(in pending, null));
            }

            // WHY: Record.Exception runs this cleanup inline; no callback escapes the arena-owning test scope.
            // ReSharper disable once AccessToDisposedClosure
            arena.Dispose();
        });

        arena.Dispose();
        var reuse = Record.Exception(() => arena.Commit(in pending, new Payload("late")));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.IsType<ObjectDisposedException>(reuse);
    }

    [Fact]
    public void CaptureRelease_AStale_ReleasePreservesPrimaryAndCleanupObjectsWithoutHidingTheFault()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var index = Create(arena, "retired");
        arena.CaptureRelease(index, null);
        var primary = new IOException("primary");

        // Act
        var error = arena.CaptureRelease(index, primary);

        // Assert
        var errors = Assert.IsType<AggregateException>(error)
            .InnerExceptions;

        Assert.Same(primary, errors[0]);
        Assert.IsType<InvalidOperationException>(errors[1]);
        Assert.True(arena.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Reserve_ObservedPendingCompensationAndFree_ReuseRetainOnePayloadUnitPerActualOwner()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("controlled pending payload");

        // Act
        var ticket = arena.Reserve();
        var pending = arena.Observe();
        var error = arena.Cancel(in ticket, marker);
        var index = Create(arena, "committed");
        var committed = arena.Observe();
        var before = observations.Capture();
        var cleanup = arena.CaptureRelease(index, null);
        var retired = arena.Observe();
        arena.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.Equal(1, pending.PendingPayloads);
        Assert.Equal(0, pending.LivePayloads);
        Assert.Same(marker, error);
        Assert.Equal(0, committed.PendingPayloads);
        Assert.Equal(1, committed.LivePayloads);
        Assert.Equal(1, committed.LiveReferences);
        Assert.Equal(0, retired.LivePayloads);
        Assert.Equal(1, retired.FreeSlots);
        GraphExecutionObservationsTests.AssertLedger(before, 1, 1);
        GraphExecutionObservationsTests.AssertLedger(final, 0, 1);
        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.LabelCommits));
        Assert.Equal(1, final.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(1, final.Work(GraphObservationMetric.Compensations));
        Assert.Equal(
            0,
            final.Capacity(GraphObservationStorage.ArenaSlots)
                .Current);

        Assert.Equal(
            committed.Capacity,
            final.Capacity(GraphObservationStorage.ArenaSlots)
                .Peak);

        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_ObservedAliases_BorrowOnlyScalarMetadataAndDoNotDuplicateThePayloadBudget()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        var root = Create(arena, "root");
        var child = Create(arena, "child", root);
        arena.CaptureRelease(root, null);
        arena.AddReference(child);
        var metadataFound = arena.TryObserveSlot(child, out var metadata);
        var summary = arena.Observe();
        var held = observations.Capture();
        arena.CaptureRelease(child, null);
        var stillLive = arena.Borrow(child)
            .Value;

        arena.CaptureRelease(child, null);
        arena.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.True(metadataFound);
        Assert.Equal(root, metadata.Parent);
        Assert.Equal(2, metadata.References);
        Assert.Equal(2, summary.LivePayloads);
        Assert.Equal(3, summary.LiveReferences);
        Assert.Equal(1, summary.MaximumParentDepth);
        Assert.Equal("child", stillLive);
        GraphExecutionObservationsTests.AssertLedger(held, 2, 2);
        Assert.Equal(
            2,
            held.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        GraphExecutionObservationsTests.AssertLedger(final, 0, 2);
        Assert.Equal(2, final.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(4, final.Work(GraphObservationMetric.AliasAcquisitions));
        Assert.Equal(4, final.Work(GraphObservationMetric.AliasReleases));
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_UnobservedArenaAndMap_KeepTheirSemanticOwnersWithoutCreatingDiagnosticViews()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<string, Payload>(arena, StringComparer.Ordinal);

        // Act
        var index = Create(arena, "root");
        map.Put("root", index);
        var arenaSummary = arena.Observe();
        var mapSummary = map.Observe();
        var slotFound = arena.TryObserveSlot(index, out _);
        var indexFound = map.ContainsObservedIndex(index);
        var semanticCount = map.Count;
        var semanticValue = arena.Borrow(index)
            .Value;

        var observedSlots = arena.ObservedSlotCount;
        map.Dispose();
        var cleanup = arena.CaptureRelease(index, null);
        arena.Dispose();

        // Assert
        Assert.Null(execution.Observations);
        Assert.Equal(default, arenaSummary);
        Assert.Equal(default, mapSummary);
        Assert.False(slotFound);
        Assert.False(indexFound);
        Assert.Equal(0, observedSlots);
        Assert.Equal(1, semanticCount);
        Assert.Equal("root", semanticValue);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(2, execution.PeakRetainedRecords);
    }

    [Fact]
    public void Create_ObservedParentScanningAndIterativeRetirement_AccountForTheActualDeepChain()
    {
        // Arrange
        const int depth = 32;
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = depth },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        var leaf = Create(arena, "root");

        for (var index = 1; index < depth; index++)
        {
            var next = Create(arena, "child", leaf);
            arena.CaptureRelease(leaf, null);
            leaf = next;
        }

        var summary = arena.Observe();
        var cleanup = arena.CaptureRelease(leaf, null);
        arena.Dispose();
        var snapshot = observations.Capture();

        // Assert
        Assert.Equal(depth, summary.LivePayloads);
        Assert.Equal(depth, summary.LiveReferences);
        Assert.Equal(depth - 1, summary.MaximumParentDepth);
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.LabelCommits));
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.ArenaPayloadClears));
        Assert.Equal(
            depth * (depth - 1) / 2,
            snapshot.Work(GraphObservationMetric.ObservationParentLinksScanned));

        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, depth);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static GraphExecutionScope Scope(
        long maximum
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = maximum },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static int Create(
        GraphSearchLabelArena<Payload> arena,
        string value,
        int parent = -1
    )
    {
        var reservation = arena.Reserve(parent);

        return arena.Commit(in reservation, new Payload(value));
    }

    private static Payload Construct(
        Exception failure
    ) => throw failure;

    private readonly record struct Payload(string Value);

    private sealed class TestClock : TimeProvider
    {
        internal long Ticks { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }
}
