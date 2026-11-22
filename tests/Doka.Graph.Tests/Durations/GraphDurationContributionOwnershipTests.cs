namespace Doka.Graph.Tests;

public sealed class GraphDurationContributionOwnershipTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public async Task Retain_ExactOutputOverlap_IsReservedBeforeTheNextRow(
        long capacity,
        bool completes
    )
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Constant(
                    new GraphTimeWindow(
                        GraphDurationContributionTests.Utc(0),
                        GraphDurationContributionTests.Utc(1)),
                    TimeSpan.FromTicks(1))),
            GraphDurationContributionTests.Rule(0, 1, 2, 1));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        IGraphDurationContributionCursor? cursor = null;
        var reserved = false;
        var count = 0;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            execution.Retain(1);
            reserved = true;
            cursor = await source.OpenAsync(new GraphTickRange(0, 1), execution, TestContext.Current.CancellationToken);

            while (await cursor.ReadAsync(1, TestContext.Current.CancellationToken) is { } batch)
            {
                using (batch)
                {
                    count += batch.Count;
                }
            }
        });

        var cleanup = await GraphReadCleanup.CaptureAsync(cursor, null);

        if (reserved)
        {
            execution.Release(1);
        }

        // Assert
        Assert.Null(cleanup);
        Assert.Equal(completes, error is null);
        Assert.Equal(
            completes
                ? 1
                : 0,
            count);

        Assert.Equal(0, execution.RetainedRecords);

        if (!completes)
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
    }

    [Fact]
    public async Task ReadAsync_FailedSecondProfileAppend_DoesNotCommitTheUnhandedFirstPrefix()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(1)),
                TimeSpan.FromTicks(1)),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(2),
                    GraphDurationContributionTests.Utc(3)),
                TimeSpan.FromTicks(2)),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await new GraphDurationProfileSource(profile).OpenAsync(
            new GraphTickRange(0, 3),
            execution,
            TestContext.Current.CancellationToken);

        var before = cursor.Coverage;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(2, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(before, cursor.Coverage);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Hard_EndClosesUtcGenerationWithoutReplayingExcludedFiniteCount()
    {
        // Arrange
        var clock = new ArmedContributionClock();
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(
                        GraphDurationContributionTests.Utc(0),
                        GraphDurationContributionTests.Utc(1)),
                    TimeSpan.FromTicks(1),
                    GraphDurationContributionTests.Utc(0),
                    1,
                    1)),
            GraphDurationContributionTests.Rule(0, 1, 2, 10_000, hardEnd: 1));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 8,
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 20_000),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var row = first![0];
        first.Dispose();
        clock.Armed = true;
        var next = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
        Assert.Equal(new GraphDurationFunction(1, 1, 1), row.Function);
        Assert.Null(next);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(20_000, cursor.Coverage.ProvenUntilExclusive);
        Assert.False(cursor.Coverage.IsSourceExhausted);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_IrrelevantPrototypeSections_DoNotBecomeRetainedIndexContinuations()
    {
        // Arrange
        var sections = new GraphDurationSection[257];
        sections[0] = new GraphDurationSection.Constant(
            new GraphTimeWindow(
                GraphDurationContributionTests.Utc(0),
                GraphDurationContributionTests.Utc(1)),
            TimeSpan.FromTicks(2));

        for (var index = 1; index < sections.Length; index++)
        {
            sections[index] = new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(1000 + index * 2),
                    GraphDurationContributionTests.Utc(1001 + index * 2)),
                TimeSpan.FromTicks(3));
        }

        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(sections),
            GraphDurationContributionTests.Rule(0, 1, 1, 1));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 1), execution, TestContext.Current.CancellationToken);

        // Act
        var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var row = batch![0];
        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(new GraphDurationFunction(2, 0, 1), row.Function);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_SourceAndCleanupFailures_RemainTheOriginalObjects()
    {
        // Arrange
        var primary = new ArgumentException("cut read");
        var cleanup = new InvalidOperationException("cut cleanup");
        var cuts = new ContributionCutProbe([])
        {
            ReadFailure = primary,
            DisposeFailure = cleanup,
        };

        var source = Source(cuts);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor =
            await source.OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, failures);
        Assert.Contains(cleanup, failures);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(cursor.Coverage.IsComplete);
    }

    [Fact]
    public async Task ReadAsync_OperationCancellation_InterruptsSuspendedTrueCutReadWithoutALeakedOwner()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cuts = new ContributionCutProbe([]) { ReadGate = gate };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellation.Token);

        execution.Retain(1);
        var cursor = await Source(cuts)
            .OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        // Act
        var pending = cursor
            .ReadAsync(1, cancellation.Token)
            .AsTask();

        var suspended = cuts.ReadStarted && !pending.IsCompleted;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var error = await Record.ExceptionAsync(async () => await pending);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.True(suspended);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(cursor.Coverage.IsComplete);
    }

    [Fact]
    public async Task ReadAsync_IncompleteCutEof_CannotCertifyAValidContribution()
    {
        // Arrange
        var cuts = new ContributionCutProbe([]) { Complete = false };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await Source(cuts)
            .OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_SortBudgetFailure_IsNotWrappedAsAComparerError()
    {
        // Arrange
        var clock = new ArmedContributionClock();
        var raw = new GraphJourneyTemporalRange[32];

        for (var index = 0; index < raw.Length; index++)
        {
            raw[index] = new GraphJourneyTemporalRange(100 - index * 2, 101 - index * 2);
        }

        var cuts = new ContributionCutProbe(raw) { BeforeEof = () => clock.Armed = true };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 256,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await Source(cuts)
            .OpenAsync(new GraphTickRange(0, 200), execution, TestContext.Current.CancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, cuts.DisposeCalls);
    }

    [Fact]
    public async Task ReadAsync_ConsumerPause_UsesTheOriginalClockAndReleasesUnconsumedRows()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 128,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await Source(null)
            .OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        // Act
        var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var before = cursor.Coverage;
        clock.Ticks = 10;
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        batch?.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(before, cursor.Coverage);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Throws<ObjectDisposedException>(() => _ = batch!.Count);
    }

    [Fact]
    public async Task ReadAsync_ProjectionAndRecurrence_DoNotSpendAnUnrequestedGraphExamination()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 128,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await Source(null)
            .OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        var count = 0;

        // Act
        while (await cursor.ReadAsync(1, TestContext.Current.CancellationToken) is { } batch)
        {
            using (batch)
            {
                count += batch.Count;
            }
        }

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(2, count);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static GraphRecurringDurationSource Source(
        IGraphJourneyAvailabilitySource? cuts
    ) => new(
        GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(GraphDurationContributionTests.Utc(0), GraphDurationContributionTests.Utc(2)),
                TimeSpan.FromTicks(1))),
        GraphDurationContributionTests.Rule(0, 2, 4, 2),
        cuts);
}

internal sealed class ArmedContributionClock : TimeProvider
{
    private long _ticks;
    internal bool Armed { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Armed
        ? ++_ticks
        : 0;
}

/// <summary>Provides deliberate raw order, source incompleteness and original failure objects.</summary>
internal sealed class ContributionCutProbe : IGraphJourneyAvailabilitySource
{
    private readonly GraphJourneyTemporalRange[] _rows;

    internal ContributionCutProbe(
        GraphJourneyTemporalRange[] rows
    )
    {
        _rows = rows;
    }

    internal Exception? ReadFailure { get; init; }

    internal Exception? DisposeFailure { get; init; }

    internal Action? BeforeEof { get; init; }

    internal TaskCompletionSource? ReadGate { get; init; }

    internal bool ReadStarted { get; private set; }

    internal bool Complete { get; init; } = true;

    internal int DisposeCalls { get; private set; }

    public bool IsUnbounded => false;

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly ContributionCutProbe _owner;
        private bool _disposed;
        private int _position;

        internal Cursor(
            ContributionCutProbe owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.ReadStarted = true;

            if (_owner.ReadGate is { } gate)
            {
                await gate
                    .Task
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_owner.ReadFailure is { } primary)
            {
                throw primary;
            }

            if (_position == _owner._rows.Length)
            {
                _owner.BeforeEof?.Invoke();
                Coverage = new GraphJourneyTemporalCoverage(
                    _demand,
                    _owner.Complete
                        ? _demand.EndExclusive
                        : _demand.StartInclusive,
                    _owner.Complete);

                return null;
            }

            var batch = new GraphJourneyWindowBatch(_execution, 1);

            try
            {
                var row = _owner._rows[_position++];
                batch.Append(row.StartInclusive, row.EndExclusive);

                return batch;
            }
            catch
            {
                batch.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.DisposeCalls++;

                if (_owner.DisposeFailure is { } cleanup)
                {
                    throw cleanup;
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
