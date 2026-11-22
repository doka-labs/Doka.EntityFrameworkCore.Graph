namespace Doka.Graph.Tests;

public sealed class CalendarZoneCaptureTests
{
    [Theory]
    [InlineData("utc")]
    [InlineData("seasonal")]
    [InlineData("disabled")]
    [InlineData("named")]
    public void Capture_Accounted_CapturePreservesTheOrdinaryRawSnapshot(
        string form
    )
    {
        // Arrange
        var zone = Zone(form);
        var expected = CalendarZonePreparation.Capture(zone);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var winter = CalendarTestFixtures.Utc(2026, 1, 1);
        var summer = CalendarTestFixtures.Utc(2026, 7, 1);

        // Act
        using var capture = CalendarZonePreparation.Capture(zone, execution);
        var actual = capture.Snapshot;

        // Assert
        Assert.NotSame(zone, actual.Zone);
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.BaseOffsetTicks, actual.BaseOffsetTicks);
        Assert.Equal(expected.Rules.ToArray(), actual.Rules.ToArray());
        Assert.Equal(expected.Offsets.ToArray(), actual.Offsets.ToArray());
        Assert.Equal(expected.Zone.SupportsDaylightSavingTime, actual.Zone.SupportsDaylightSavingTime);
        Assert.Equal(expected.Zone.GetUtcOffset(winter), actual.Zone.GetUtcOffset(winter));
        Assert.Equal(expected.Zone.GetUtcOffset(summer), actual.Zone.GetUtcOffset(summer));
        Assert.Equal(1L + actual.Rules.Length * 2L + actual.Offsets.Length, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void Capture_Each_CaptureCapacityEitherReservesTheCompleteSnapshotOrReleasesEveryRecord(
        long capacity
    )
    {
        // Arrange
        var zone = Zone("seasonal");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        CalendarZoneCapture? capture = null;

        // Act
        var failure = Record.Exception(() => capture = CalendarZonePreparation.Capture(zone, execution));
        var retainedAtCompletion = execution.RetainedRecords;
        capture?.Dispose();

        // Assert
        if (capacity < 9)
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(failure);
            Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Null(capture);
            Assert.Equal(0, retainedAtCompletion);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(capture);
            Assert.Equal(5, retainedAtCompletion);
            Assert.Equal(9, execution.PeakRetainedRecords);
        }

        Assert.InRange(execution.PeakRetainedRecords.GetValueOrDefault(), 0, capacity);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_RawFrameworkContainer_RequiresItsReservationBeforeAnyRuleCopy()
    {
        // Arrange
        var zone = Zone("seasonal");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var failure =
            Assert.Throws<GraphBudgetExceededException>(() => CalendarZonePreparation.Capture(zone, execution));

        // Assert
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Equal(1, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dispose_Disposal_RetiresNativeAndPreparedStorageOnceAndClosesSnapshotAccess(
        bool disabled
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(
            Zone(
                disabled
                    ? "disabled"
                    : "seasonal"),
            execution);

        var retained = execution.RetainedRecords;

        // Act
        capture.Dispose();
        capture.Dispose();
        var failure = Record.Exception(() => capture.Snapshot);

        // Assert
        Assert.Equal(5, retained);
        Assert.Equal(9, execution.PeakRetainedRecords);
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Capture_CancellationDuring_CaptureReleasesPendingAndPublishedContainerReservations(
        int cancelAt
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var clock = new CancellationClock(cancellation, cancelAt);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxElapsedTime = TimeSpan.FromDays(1),
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        var zone = Zone("seasonal");

        // Act
        var failure = Assert.Throws<OperationCanceledException>(() => CalendarZonePreparation.Capture(zone, execution));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.True(clock.Reads >= cancelAt);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_ElapsedBudgetDuringNative_FreezeReleasesTheAlreadyCapturedRawRules()
    {
        // Arrange
        var clock = new CountingClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxElapsedTime = TimeSpan.FromTicks(4),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var zone = Zone("seasonal");

        // Act
        var failure =
            Assert.Throws<GraphBudgetExceededException>(() => CalendarZonePreparation.Capture(zone, execution));

        // Assert
        Assert.Equal(GraphBudgetKind.ElapsedTime, failure.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(failure));
        Assert.Equal(3, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_MalformedActualRawContainer_RetainsItsClassifiedConstructionFailureWithoutLeaking()
    {
        // Arrange
        var first = Adjustment(2025);
        TimeZoneInfo.AdjustmentRule[] rules = [first, Adjustment(2026)];
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Capture-malformed",
            TimeSpan.Zero,
            "Capture malformed",
            "Standard",
            "Daylight",
            rules,
            disableDaylightSavingTime: true);

        // WHY: This framework branch retains the actual caller container; duplicate raw order is observable.
        rules[1] = first;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var failure = Assert.Throws<GraphRecurrenceException>(() => CalendarZonePreparation.Capture(zone, execution));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, failure.Reason);
        Assert.Equal(4, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Release_Release_PreservesTheOriginalPrimaryAndRemainsIdempotent()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(Zone("seasonal"), execution);
        var primary = new InvalidOperationException("Primary probe.");

        // Act
        var failure = capture.Release(primary);
        var repeated = capture.Release(primary);

        // Assert
        Assert.Same(primary, failure);
        Assert.Same(primary, repeated);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Release_IndependentAccountingFailure_KeepsThePrimaryFirstAndDoesNotRetryRetiredOwnership()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(Zone("seasonal"), execution);
        var primary = new InvalidOperationException("Primary probe.");

        // WHY: An independent accounting misuse is an adversarial cleanup failure, not malformed zone data.
        execution.Release(5);

        // Act
        var failure = capture.Release(primary);
        capture.Dispose();

        // Assert
        var combined = Assert.IsType<AggregateException>(failure);
        Assert.Equal(2, combined.InnerExceptions.Count);
        Assert.Same(primary, combined.InnerExceptions[0]);
        Assert.IsType<InvalidOperationException>(combined.InnerExceptions[1]);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_MissingNamedZone_RemainsANativePrerequisiteFailureWithoutSnapshotOwnership()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var failure = Record.Exception(() => CalendarZonePreparation.Capture(
            "Doka-Graph-Unknown-Zone-7071cc24",
            execution));

        // Assert
        Assert.IsType<TimeZoneNotFoundException>(failure);
        Assert.Equal(0, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_AlreadyCanceledNamed_CaptureDoesNotAttemptAnUnavailableZoneLookup()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellation.Token);

        // Act
        var failure = Assert.Throws<OperationCanceledException>(() => CalendarZonePreparation.Capture(
            "Doka-Graph-Unknown-Zone-7071cc24",
            execution));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_One_CaptureCanPrepareSeveralRulesWithoutRecapturingZoneStorage()
    {
        // Arrange
        var zone = Zone("seasonal");
        var firstRule = CalendarTestFixtures.Raw() with { TimeZoneId = zone.Id };
        var secondRule = firstRule with { AnchorUtc = CalendarTestFixtures.Utc(2026, 2, 1) };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        using var capture = CalendarZonePreparation.Capture(zone, execution);
        var first = CalendarRecurrencePreparation.Prepare(firstRule, capture.Snapshot);
        var second = CalendarRecurrencePreparation.Prepare(secondRule, capture.Snapshot);

        // Assert
        Assert.Same(capture.Snapshot, first.Zone);
        Assert.Same(first.Zone, second.Zone);
        Assert.NotEqual(first.AnchorLocalDate, second.AnchorLocalDate);
        Assert.Equal(5, execution.RetainedRecords);
        Assert.Equal(9, execution.PeakRetainedRecords);
    }

    [Fact]
    public void Capture_AccountedSnapshot_OwnsItsActualRawContainerIndependentlyOfTheCaller()
    {
        // Arrange
        var first = Adjustment(2025);
        TimeZoneInfo.AdjustmentRule[] rules = [first, Adjustment(2026)];
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Capture-mutable",
            TimeSpan.Zero,
            "Capture mutable",
            "Standard",
            "Daylight",
            rules,
            disableDaylightSavingTime: true);

        var expected = CalendarZonePreparation.Capture(zone);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        using var capture = CalendarZonePreparation.Capture(zone, execution);
        rules[1] = first;

        // Assert
        Assert.Equal(expected.Rules.ToArray(), capture.Snapshot.Rules.ToArray());
        Assert.Equal(2026, capture.Snapshot.Rules[1].DateStart.Year);
        Assert.False(capture.Snapshot.Zone.SupportsDaylightSavingTime);
        Assert.Equal(7, execution.RetainedRecords);
    }

    [Fact]
    public void Capture_Named_CapturePublishesTheActualFrameworkZoneIdentity()
    {
        // Arrange
        const string zoneId = "Europe/Berlin";
        var expected = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        using var capture = CalendarZonePreparation.Capture(zoneId, execution);

        // Assert
        Assert.Equal(expected.Id, capture.Snapshot.Id);
        Assert.Equal(expected.BaseUtcOffset.Ticks, capture.Snapshot.BaseOffsetTicks);
        Assert.NotSame(expected, capture.Snapshot.Zone);
        Assert.NotEmpty(capture.Snapshot.Rules.ToArray());
    }

    [Fact]
    public void Capture_Unbounded_CaptureKeepsRetainedAccountingExplicitlyUnmeasured()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var capture = CalendarZonePreparation.Capture(Zone("seasonal"), execution);
        capture.Dispose();

        // Assert
        Assert.Null(execution.RetainedRecords);
        Assert.Null(execution.PeakRetainedRecords);
        Assert.Equal(0, execution.ExaminedTransitions);
    }

    [Fact]
    public void Capture_Capture_NeverChargesGraphTransitionsOrConsultsAnAbsentClockBudget()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxExaminedTransitions = 0,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var zone = Zone("seasonal");

        // Act
        var capture = CalendarZonePreparation.Capture(zone, execution);
        capture.Dispose();

        // Assert
        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static TimeZoneInfo Zone(
        string form
    ) => form switch
    {
        "utc" => TimeZoneInfo.Utc,
        "named" => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "seasonal" or "disabled" => TimeZoneInfo.CreateCustomTimeZone(
            "Capture-" + form,
            TimeSpan.Zero,
            "Capture fixture",
            "Standard",
            "Daylight",
            [Adjustment(2026)],
            disableDaylightSavingTime: form is "disabled"),
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };

    private static TimeZoneInfo.AdjustmentRule Adjustment(
        int year
    )
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);

        return TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(year, 1, 1),
            new DateTime(year, 12, 31),
            TimeSpan.FromHours(1),
            start,
            end);
    }

    private sealed class CountingClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks++;
    }

    private sealed class CancellationClock : TimeProvider
    {
        private readonly int _cancelAt;
        private readonly CancellationTokenSource _cancellation;

        public CancellationClock(
            CancellationTokenSource cancellation,
            int cancelAt
        )
        {
            _cancellation = cancellation;
            _cancelAt = cancelAt;
        }

        internal int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            Reads++;

            if (Reads == _cancelAt)
            {
                _cancellation.Cancel();
            }

            return 0;
        }
    }
}
