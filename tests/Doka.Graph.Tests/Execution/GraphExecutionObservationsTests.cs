namespace Doka.Graph.Tests;

public sealed class GraphExecutionObservationsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(3L)]
    public void Retain_ObservedOwnership_IsIndependentOfOptionalBudgetMeasurement(
        long? limit
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, limit);

        // Act
        execution.Retain(2, GraphRetainedRole.LabelPayload);
        execution.Retain(1, GraphRetainedRole.StateKeyEntry);
        var held = observations.Capture();
        var budgetHeld = execution.RetainedRecords;
        var budgetPeak = execution.PeakRetainedRecords;
        execution.Release(1, GraphRetainedRole.StateKeyEntry);
        execution.Release(2, GraphRetainedRole.LabelPayload);
        var final = observations.Capture();

        // Assert
        AssertLedger(held, 3, 3);
        Assert.Equal(
            2,
            held.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.StateKeyEntry)
                .AtGlobalPeak);

        Assert.Equal(
            limit is null
                ? null
                : 3L,
            budgetHeld);

        Assert.Equal(
            limit is null
                ? null
                : 3L,
            budgetPeak);

        AssertLedger(final, 0, 3);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.Equal(
            limit is null
                ? null
                : 0L,
            execution.RetainedRecords);
    }

    [Fact]
    public void Retain_ZeroAndDeniedReservations_PublishNoPhantomRoleLifecycle()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 0);

        // Act
        execution.Retain(0, GraphRetainedRole.LabelPayload);
        execution.Release(0, GraphRetainedRole.LabelPayload);
        var denied = Record.Exception(() => execution.Retain(1, GraphRetainedRole.LabelPayload));
        var snapshot = observations.Capture();

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.True(execution.IsEligibleBudgetStop(budget));
        AssertLedger(snapshot, 0, 0);
        Assert.Equal(0, snapshot.Acquired);
        Assert.Equal(0, snapshot.Released);
        Assert.Equal(0, snapshot.RecordingOperations);
    }

    [Fact]
    public void Retain_TheGlobalPeak_CopiesItsActualDecompositionInsteadOfAddingIndependentRolePeaks()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 4);

        // Act
        execution.Retain(3, GraphRetainedRole.LabelPayload);
        execution.Release(3, GraphRetainedRole.LabelPayload);
        execution.Retain(4, GraphRetainedRole.ProjectionRow);
        execution.Release(4, GraphRetainedRole.ProjectionRow);
        var snapshot = observations.Capture();

        // Assert
        AssertLedger(snapshot, 0, 4);
        Assert.Equal(
            3,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .Peak);

        Assert.Equal(
            4,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Peak);

        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(7, snapshot.Acquired);
        Assert.Equal(7, snapshot.Released);
    }

    [Fact]
    public void ReleaseMany_Grouped_ReleasePublishesOneActualTotalWithBothRolesAndNoAcquisitionChurn()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 3);
        execution.Retain(1, GraphRetainedRole.ProjectionBatch);
        execution.Retain(2, GraphRetainedRole.ProjectionRow);

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.ProjectionBatch),
            new(2, GraphRetainedRole.ProjectionRow),
        ];

        var cleanup = GraphReadCleanup.ReleaseMany(execution, releases, null);
        var snapshot = observations.Capture();

        // Assert
        Assert.Null(cleanup);
        AssertLedger(snapshot, 0, 3);
        Assert.Equal(3, snapshot.RecordingOperations);
        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionBatch)
                .Released);

        Assert.Equal(
            2,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(3, snapshot.Acquired);
        Assert.Equal(3, snapshot.Released);
    }

    [Fact]
    public void Cancel_CanceledExecution_StillClearsARealBatchAndItsGroupedObservedOwnership()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: cancellation.Token);

        var batch = new GraphEdgeBatch<int, int>(execution, 3);
        batch.Append(1, 11, EdgeKind.Directed);

        // Act
        cancellation.Cancel();
        var error = Record.Exception(batch.Dispose);
        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.True(execution.CancellationToken.IsCancellationRequested);
        AssertLedger(snapshot, 0, 2);
        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionBatch)
                .Released);

        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, snapshot.Work(GraphObservationMetric.BatchCleanups));
        Assert.Equal(3, snapshot.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(
            0,
            snapshot.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void ReleaseMany_AFailedRealGrouped_ReleaseKeepsThePrimaryAndPublishesNoPartialRoleRelease()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 1);
        execution.Retain(1, GraphRetainedRole.LabelPayload);
        var primary = new IOException("original operation");

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.LabelPayload),
            new(1, GraphRetainedRole.StateKeyEntry),
        ];

        var error = GraphReadCleanup.ReleaseMany(execution, releases, primary);
        var unchanged = observations.Capture();
        execution.Release(1, GraphRetainedRole.LabelPayload);
        var final = observations.Capture();

        // Assert
        var errors = Assert.IsType<AggregateException>(error)
            .InnerExceptions;

        Assert.Same(primary, errors[0]);
        Assert.IsType<InvalidOperationException>(errors[1]);
        AssertLedger(unchanged, 1, 1);
        Assert.Equal(0, unchanged.Released);
        AssertLedger(final, 0, 1);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_Captured_ReportsRemainIndependentAfterMoreEventsAndCollectorReuseInvalidatesOnlyMeasurement()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var first = Scope(observations, 2);
        first.Retain(1, GraphRetainedRole.LabelPayload);

        // Act
        var earlier = observations.Capture();
        first.Release(1, GraphRetainedRole.LabelPayload);
        var second = Scope(observations, 2);
        var error = Record.Exception(() =>
        {
            second.Retain(1, GraphRetainedRole.ProjectionRow);
            second.Release(1, GraphRetainedRole.ProjectionRow);
        });

        var later = observations.Capture();

        // Assert
        AssertLedger(earlier, 1, 1);
        Assert.Equal(
            0,
            earlier.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Null(error);
        Assert.False(later.IsValid);
        Assert.NotEqual(
            GraphObservationInvalidity.None,
            later.Invalidity & GraphObservationInvalidity.CollectorReused);

        Assert.Equal(0, first.RetainedRecords);
        Assert.Equal(0, second.RetainedRecords);
        Assert.Equal(1, earlier.ObservedRetained);
    }

    [Fact]
    public void ChangeCapacity_FixedStorage_ReportsCapacitySlotsWorkCountsAndSignedEncodingBytesAsSeparateUnits()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 0);
        var positive = new BigInteger(128);
        var negative = new BigInteger(-129);

        // Act
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 0, 8);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 0, 4);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 8, 16);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 16, 0);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 4, 0);
        observations.RecordWork(GraphObservationMetric.ProjectionRowsCopied, 3);
        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in positive);
        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in negative);
        var snapshot = observations.Capture();

        // Assert
        AssertLedger(snapshot, 0, 0);
        var capacity = snapshot.Capacity(GraphObservationStorage.ProjectionSlots);
        Assert.Equal(0, capacity.Current);
        Assert.Equal(20, capacity.Peak);
        Assert.Equal(20, capacity.AddedSlots);
        Assert.Equal(20, capacity.WithdrawnSlots);
        Assert.Equal(3, capacity.Growths);
        Assert.Equal(3, snapshot.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(
            2,
            snapshot.Magnitude(GraphObservationNumeric.TemporalBound)
                .Observations);

        Assert.Equal(
            2,
            snapshot.Magnitude(GraphObservationNumeric.TemporalBound)
                .MaximumSignedBytes);

        Assert.Equal(5, GraphExecutionObservations.FixedArrayCount);
        Assert.Equal(
            (int)GraphRetainedRole.Count * 5
            + (int)GraphObservationMetric.Count
            + (int)GraphObservationStorage.Count * 5
            + (int)GraphObservationNumeric.Count * 2,
            GraphExecutionObservations.FixedLongSlots);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Retain_BadDiagnosticInputAndUnderflow_DoNotInventAQueryError(
        int fault
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 1);

        // Act
        var error = Record.Exception(() =>
        {
            var role = fault == 4
                ? (GraphRetainedRole)byte.MaxValue
                : GraphRetainedRole.LabelPayload;

            execution.Retain(1, role);

            switch (fault)
            {
                case 0:
                    observations.RecordWork((GraphObservationMetric)int.MaxValue);

                    break;
                case 1:
                    observations.RecordWork(GraphObservationMetric.LabelCommits, -1);

                    break;
                case 2:
                    observations.ChangeCapacity(GraphObservationStorage.ArenaSlots, 1, 0);

                    break;
            }

            execution.Release(
                1,
                fault == 3
                    ? GraphRetainedRole.StateKeyEntry
                    : role);
        });

        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.False(snapshot.IsValid);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, execution.PeakRetainedRecords);
    }

    [Fact]
    public void RecordWork_WorkAndUnmeasuredLifecycleOverflow_InvalidateObservationWithoutCreatingAnEnforcedBudget()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, null);

        // Act
        var error = Record.Exception(() =>
        {
            observations.RecordWork(GraphObservationMetric.LabelCommits, long.MaxValue);
            observations.RecordWork(GraphObservationMetric.LabelCommits);
            execution.Retain(long.MaxValue, GraphRetainedRole.LabelPayload);
            execution.Release(long.MaxValue, GraphRetainedRole.LabelPayload);
            execution.Retain(1, GraphRetainedRole.LabelPayload);
            execution.Release(1, GraphRetainedRole.LabelPayload);
        });

        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.False(snapshot.IsValid);
        Assert.NotEqual(
            GraphObservationInvalidity.None,
            snapshot.Invalidity & GraphObservationInvalidity.ArithmeticOverflow);

        Assert.Equal(long.MaxValue, snapshot.Work(GraphObservationMetric.LabelCommits));
        Assert.Null(execution.RetainedRecords);
        Assert.Null(execution.PeakRetainedRecords);
    }

    [Fact]
    public async Task WaitAsync_ConcurrentHeldOwners_KeepCounterAndLedgerLinearizationAndExactPeakDecomposition()
    {
        // Arrange
        const int owners = 16;
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, owners);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var tasks = new Task[owners];
        var cancellationToken = TestContext.Current.CancellationToken;

        for (var index = 0; index < owners; index++)
        {
            var role = index % 2 == 0
                ? GraphRetainedRole.LabelPayload
                : GraphRetainedRole.ProjectionRow;

            tasks[index] = Task.Run(
                async () =>
                {
                    var acquired = false;

                    try
                    {
                        try
                        {
                            execution.Retain(1, role);
                            acquired = true;
                        }
                        finally
                        {
                            if (Interlocked.Increment(ref arrived) == owners)
                            {
                                held.TrySetResult();
                            }
                        }

                        await release.Task.WaitAsync(cancellationToken);
                    }
                    finally
                    {
                        if (acquired)
                        {
                            execution.Release(1, role);
                        }
                    }
                },
                cancellationToken);
        }

        GraphExecutionObservations.Snapshot snapshot;
        long? actual;

        // Act
        try
        {
            await held.Task.WaitAsync(cancellationToken);
            snapshot = observations.Capture();
            actual = execution.RetainedRecords;
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(tasks);
        var final = observations.Capture();

        // Assert
        AssertLedger(snapshot, owners, owners);
        Assert.Equal(owners, actual);
        Assert.Equal(
            owners / 2,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            owners / 2,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(owners, execution.PeakRetainedRecords);
        AssertLedger(final, 0, owners);
        Assert.Equal(0, execution.RetainedRecords);
    }

    internal static void AssertLedger(
        GraphExecutionObservations.Snapshot snapshot,
        long current,
        long peak
    )
    {
        Assert.True(snapshot.IsValid, snapshot.Invalidity.ToString());
        Assert.Equal(current, snapshot.ObservedRetained);
        Assert.Equal(peak, snapshot.ObservedPeak);
        Assert.Equal(current, snapshot.Acquired - snapshot.Released);
        long currentSum = 0;
        long peakSum = 0;

        foreach (var role in snapshot.Roles)
        {
            Assert.Equal(role.Current, role.Acquired - role.Released);
            Assert.True(role.Peak >= role.Current);
            currentSum += role.Current;
            peakSum += role.AtGlobalPeak;
        }

        Assert.Equal(current, currentSum);
        Assert.Equal(peak, peakSum);
    }

    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long? limit
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = limit },
        observations: observations,
        timeProvider: null,
        cancellationToken: TestContext.Current.CancellationToken);
}
