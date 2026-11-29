namespace Doka.Graph.Tests;

public sealed class CalendarZonePartitionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Create_RawInclusiveUtcEndpoints_RetainEveryOneTickCell(
        long offset
    )
    {
        // Arrange
        var origin = new DateTime(
                2026,
                6,
                1,
                12,
                0,
                0,
                DateTimeKind.Utc).Ticks
            + 1234;

        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.TickIsland(origin, offset));
        var execution = CalendarReferenceOracle.Scope();
        var observed = new List<(long Start, long End, long Offset)>();

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            origin - 3,
            origin + 6,
            TestContext.Current.CancellationToken);

        for (var index = 0; index < partition.Count; index++)
        {
            var cell = partition[index];
            observed.Add((cell.Start, cell.End, cell.OffsetTicks));
        }

        partition.Dispose();

        // Assert
        Assert.Equal(
            new[] { (origin - 3, origin, 0L), (origin, origin + 3, offset), (origin + 3, origin + 6, 0L) },
            observed);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_LeapToCommon_AddYearsClampEmitsBothFebruaryPredicatePreimages()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(NormalizedYearZone(2024));
        var execution = CalendarReferenceOracle.Scope();
        var start = new DateTime(2024, 2, 28).Ticks;
        var end = new DateTime(2024, 3, 1).Ticks;
        CalendarReferenceOracle.OffsetInterval[] literal =
        [
            new(start, new DateTime(2024, 2, 28, 12, 0, 0).Ticks, 3 * TimeSpan.TicksPerHour),
            new(
                new DateTime(2024, 2, 28, 12, 0, 0).Ticks,
                new DateTime(2024, 2, 29).Ticks,
                2 * TimeSpan.TicksPerHour),
            new(
                new DateTime(2024, 2, 29).Ticks,
                new DateTime(2024, 2, 29, 12, 0, 0).Ticks,
                3 * TimeSpan.TicksPerHour),
            new(new DateTime(2024, 2, 29, 12, 0, 0).Ticks, end, 2 * TimeSpan.TicksPerHour),
        ];

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            start,
            end,
            TestContext.Current.CancellationToken);

        var actual = CopySuccessful(partition);
        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_CommonToLeapNormalization_KeepsMarchBoundaryAndExactEndComparison()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(NormalizedYearZone(2025));
        var execution = CalendarReferenceOracle.Scope();
        var start = new DateTime(2025, 2, 28).Ticks;
        var end = new DateTime(2025, 3, 2).Ticks;
        CalendarReferenceOracle.OffsetInterval[] literal =
        [
            new(start, new DateTime(2025, 2, 28, 12, 0, 0).Ticks, 3 * TimeSpan.TicksPerHour),
            new(
                new DateTime(2025, 2, 28, 12, 0, 0).Ticks,
                new DateTime(2025, 3, 1).Ticks,
                2 * TimeSpan.TicksPerHour),
            new(new DateTime(2025, 3, 1).Ticks, end, 2 * TimeSpan.TicksPerHour),
        ];

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            start,
            end,
            TestContext.Current.CancellationToken);

        var actual = CopySuccessful(partition);
        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(
        "Pacific/Apia",
        2011,
        12,
        30,
        10,
        -600,
        840)]
    [InlineData(
        "Asia/Kathmandu",
        1985,
        12,
        31,
        18,
        330,
        345)]
    [InlineData(
        "Australia/Lord_Howe",
        2026,
        10,
        3,
        15,
        630,
        660)]
    [InlineData(
        "Europe/Berlin",
        2026,
        3,
        29,
        1,
        60,
        120)]
    public void Create_NamedZoneNativeCells_AgreeWithLiteralUtcTransitionNeighbors(
        string zoneId,
        int year,
        int month,
        int day,
        int hour,
        int beforeMinutes,
        int afterMinutes
    )
    {
        // Arrange
        var minute = zoneId is "Asia/Kathmandu" or "Australia/Lord_Howe"
            ? 30
            : 0;

        var transition = new DateTime(
            year,
            month,
            day,
            hour,
            minute,
            0,
            DateTimeKind.Utc).Ticks;

        var snapshot = CalendarZonePreparation.Capture(zoneId);
        var execution = CalendarReferenceOracle.Scope();

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            transition - 1,
            transition + 2,
            TestContext.Current.CancellationToken);

        var actual = CopySuccessful(partition);
        partition.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new CalendarReferenceOracle.OffsetInterval(
                    transition - 1,
                    transition,
                    beforeMinutes * TimeSpan.TicksPerMinute),
                new CalendarReferenceOracle.OffsetInterval(
                    transition,
                    transition + 2,
                    afterMinutes * TimeSpan.TicksPerMinute),
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void Create_PositiveAndZeroPartitionCapacityFailures_ReleaseAllAcquiredRecords(
        long capacity
    )
    {
        // Arrange
        var origin = new DateTime(
                2026,
                6,
                1,
                12,
                0,
                0,
                DateTimeKind.Utc).Ticks
            + 1234;

        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.TickIsland(origin, 1));
        var execution = CalendarReferenceOracle.Scope(capacity);

        // Act
        var error = Assert.Throws<GraphBudgetExceededException>(() =>
        {
            using var partition = CalendarZonePartition.Create(
                snapshot,
                execution,
                origin - 3,
                origin + 6,
                TestContext.Current.CancellationToken);
        });

        // Assert
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, error.Budget);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_FiniteUtcAxis_EndsKeepUnclampedLocalImages(
        bool maximum
    )
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Axis",
            TimeSpan.FromHours(
                maximum
                    ? 1
                    : -1),
            "Axis",
            "Axis");

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        var start = maximum
            ? DateTime.MaxValue.Ticks
            : 0;

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            start,
            start + 1,
            TestContext.Current.CancellationToken);

        var imageStart = partition[0].LocalStart;
        var imageEnd = partition[0].LocalEnd;
        partition.Dispose();

        // Assert
        Assert.Equal(
            (Int128)start
            + TimeSpan.TicksPerHour
            * (maximum
                ? 1
                : -1),
            imageStart);

        Assert.Equal(imageStart + 1, imageEnd);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_AnInactiveOverflowingRule_DoesNotRejectTheRequestedValidRule()
    {
        // Arrange
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(-10),
            start,
            end,
            TimeSpan.FromHours(24));

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Deferred",
            TimeSpan.Zero,
            "Deferred",
            "Standard",
            "Daylight",
            [rule]);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        var validUtc = new DateTime(
            2,
            1,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc).Ticks;

        Exception? deferred = null;
        long? valid = null;

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            new DateTime(1, 12, 31).Ticks,
            new DateTime(2, 1, 2).Ticks,
            TestContext.Current.CancellationToken);

        for (var index = 0; index < partition.Count; index++)
        {
            var cell = partition[index];

            if (cell.Start <= validUtc
                && validUtc < cell.End)
            {
                valid = cell.OffsetTicks;
            }

            deferred ??= cell.Fault;
        }

        partition.Dispose();

        // Assert
        Assert.IsType<ArgumentException>(deferred, exactMatch: false);
        Assert.Equal(14 * TimeSpan.TicksPerHour, valid);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(1, 60, 60, false, false)]
    [InlineData(9999, -60, -30, false, false)]
    [InlineData(2024, 120, 60, true, false)]
    [InlineData(2025, -120, -30, false, true)]
    [InlineData(2026, 60, 30, true, true)]
    [InlineData(2026, 60, -30, false, false)]
    public void Create_SourceMarkerAndExtremeYearCells_KeepNativeLabelsAtAllNeighborTicks(
        int year,
        int baseMinutes,
        int daylightMinutes,
        bool startMarker,
        bool endMarker
    )
    {
        // Arrange
        var start = startMarker
            ? TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1)
            : TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                new DateTime(1, 1, 1, 2, 0, 0),
                3,
                5,
                DayOfWeek.Sunday);

        var end = endMarker
            ? TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1)
            : TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                new DateTime(1, 1, 1, 3, 0, 0),
                10,
                5,
                DayOfWeek.Sunday);

        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(year, 1, 1),
            new DateTime(year, 12, 31),
            TimeSpan.FromMinutes(daylightMinutes),
            start,
            end);

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Branches",
            TimeSpan.FromMinutes(baseMinutes),
            "Branches",
            "Standard",
            "Daylight",
            [rule]);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        var first = new DateTime(year, 1, 1).Ticks;
        var last = year is 9999
            ? DateTime.MaxValue.Ticks + 1
            : new DateTime(year + 1, 1, 1).Ticks;

        var observations = new List<(long Label, long Actual)>();

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            first,
            last,
            TestContext.Current.CancellationToken);

        for (var index = 0; index < partition.Count; index++)
        {
            var cell = partition[index];

            GraphReadCleanup.Throw(cell.Fault);
            long[] witnesses = [cell.Start, cell.Start + (cell.End - cell.Start) / 2, cell.End - 1];

            // WHY: Observe each literal witness directly before releasing its partition owner.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var witness in witnesses)
            {
                observations.Add(
                    (cell.OffsetTicks,
                        zone.GetUtcOffset(new DateTime(witness, DateTimeKind.Utc))
                            .Ticks));
            }
        }

        partition.Dispose();

        // Assert
        Assert.NotEmpty(observations);

        for (var index = 0; index < observations.Count; index++)
        {
            Assert.Equal(observations[index].Label, observations[index].Actual);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData("SouthernPrevious")]
    [InlineData("EndMarkerPrevious")]
    [InlineData("NextBoth")]
    [InlineData("NextStart")]
    [InlineData("NextSouthern")]
    [InlineData("MissingNext")]
    public void Create_MultiRuleMarkerHelpers_MatchIndependentLiteralUtcIntervals(
        string scenario
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(MarkerZone(scenario));
        var execution = CalendarReferenceOracle.Scope();
        var first = new DateTime(2024, 1, 1).Ticks;
        var last = new DateTime(2025, 1, 1).Ticks;
        var march = new DateTime(2024, 3, 1, 1, 0, 0).Ticks;
        var october = new DateTime(2024, 10, 25, 1, 0, 0).Ticks;
        var fallback = new DateTime(2024, 12, 31, 22, 0, 0).Ticks - 1;
        const long standard = TimeSpan.TicksPerHour;
        const long daylight = 2 * TimeSpan.TicksPerHour;
        CalendarReferenceOracle.OffsetInterval[] literal = scenario switch
        {
            "SouthernPrevious" =>
            [
                new CalendarReferenceOracle.OffsetInterval(first, fallback, daylight),
                new CalendarReferenceOracle.OffsetInterval(fallback, last, standard),
            ],
            "EndMarkerPrevious" =>
            [
                new CalendarReferenceOracle.OffsetInterval(first, october, daylight),
                new CalendarReferenceOracle.OffsetInterval(october, last, standard),
            ],
            "MissingNext" =>
            [
                new CalendarReferenceOracle.OffsetInterval(first, march, standard),
                new CalendarReferenceOracle.OffsetInterval(march, fallback, daylight),
                new CalendarReferenceOracle.OffsetInterval(fallback, last, standard),
            ],
            _ =>
            [
                new CalendarReferenceOracle.OffsetInterval(first, march, standard),
                new CalendarReferenceOracle.OffsetInterval(march, last, daylight),
            ],
        };

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            first,
            last,
            TestContext.Current.CancellationToken);

        var actual = CoalesceSuccessful(partition);
        var native = ObserveLiteralBoundaries(snapshot.Zone, literal);
        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);
        AssertNativeWitnesses(native);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(2024)]
    [InlineData(2025)]
    public void Create_PreviousNorthernRuleFailure_PreservesBothLeapNormalizationDirections(
        int year
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(NormalizedYearZone(year, includePrevious: true));
        var execution = CalendarReferenceOracle.Scope();
        CalendarReferenceOracle.OffsetInterval[] literal = year switch
        {
            2024 =>
            [
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2024, 2, 28).Ticks,
                    new DateTime(2024, 2, 28, 12, 0, 0).Ticks,
                    3 * TimeSpan.TicksPerHour),
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2024, 2, 28, 12, 0, 0).Ticks,
                    new DateTime(2024, 2, 29).Ticks,
                    2 * TimeSpan.TicksPerHour),
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2024, 2, 29).Ticks,
                    new DateTime(2024, 2, 29, 12, 0, 0).Ticks,
                    3 * TimeSpan.TicksPerHour),
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2024, 2, 29, 12, 0, 0).Ticks,
                    new DateTime(2024, 3, 1).Ticks,
                    2 * TimeSpan.TicksPerHour),
            ],
            _ =>
            [
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2025, 2, 28).Ticks,
                    new DateTime(2025, 2, 28, 12, 0, 0).Ticks,
                    3 * TimeSpan.TicksPerHour),
                new CalendarReferenceOracle.OffsetInterval(
                    new DateTime(2025, 2, 28, 12, 0, 0).Ticks,
                    new DateTime(2025, 3, 2).Ticks,
                    2 * TimeSpan.TicksPerHour),
            ],
        };

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            literal[0].Start,
            literal[^1].End,
            TestContext.Current.CancellationToken);

        var actual = CoalesceSuccessful(partition);
        var native = ObserveLiteralBoundaries(snapshot.Zone, literal);
        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);
        AssertNativeWitnesses(native);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Create_RawTwoTickIsland_IsComparedAgainstEveryIndependentUtcPoint(
        long offset
    )
    {
        // Arrange
        var origin = new DateTime(
                2026,
                3,
                29,
                2,
                15,
                0,
                DateTimeKind.Utc).Ticks
            + 1234;

        var zone = CalendarReferenceOracle.Steps(origin, origin + 2, 0, offset, 0);
        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        CalendarReferenceOracle.OffsetInterval[] literal =
        [
            new(origin - 2, origin, 0),
            new(origin, origin + 2, offset),
            new(origin + 2, origin + 4, 0),
        ];

        var points = new List<(long Expected, long Actual)>();

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            origin - 2,
            origin + 4,
            TestContext.Current.CancellationToken);

        var actual = CoalesceSuccessful(partition);

        for (var utc = origin - 2; utc < origin + 4; utc++)
        {
            points.Add(
                (utc < origin || utc >= origin + 2
                        ? 0
                        : offset,
                    zone.GetUtcOffset(new DateTime(utc, DateTimeKind.Utc))
                        .Ticks));
        }

        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        AssertNativeWitnesses(points.ToArray());
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_NativeUtcExtremeGuard_OverridesAnInteriorRawUtcActivationCut(
        bool maximum
    )
    {
        // Arrange
        var raw = maximum
            ? new DateTime(
                9999,
                12,
                31,
                12,
                0,
                0,
                DateTimeKind.Utc)
            : new DateTime(
                1,
                1,
                1,
                12,
                0,
                0,
                DateTimeKind.Utc);

        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                raw.AddTicks(-1),
                TimeSpan.Zero,
                marker0,
                marker1),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                raw,
                DateTime.MaxValue,
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(1)),
        ];

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "ExtremeSelector",
            TimeSpan.Zero,
            "ExtremeSelector",
            "Standard",
            "Daylight",
            rules);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        var first = maximum
            ? new DateTime(9999, 12, 31).Ticks
            : 0;

        var last = maximum
            ? DateTime.MaxValue.Ticks + 1
            : new DateTime(1, 1, 3).Ticks;

        var transition = maximum
            ? first + 1
            : new DateTime(1, 1, 2).Ticks;

        CalendarReferenceOracle.OffsetInterval[] literal = [new(first, transition, 0), new(transition, last, 1)];

        // Act
        var partition = CalendarZonePartition.Create(
            snapshot,
            execution,
            first,
            last,
            TestContext.Current.CancellationToken);

        var actual = CoalesceSuccessful(partition);
        var native = ObserveLiteralBoundaries(snapshot.Zone, literal);
        partition.Dispose();

        // Assert
        Assert.Equal(literal, actual);
        AssertNativeWitnesses(native);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static TimeZoneInfo NormalizedYearZone(
        int year,
        bool includePrevious = false
    )
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 15, 0, 0), 2, 28);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(year, 1, 1),
            new DateTime(year, 12, 31),
            TimeSpan.FromHours(1),
            start,
            end);

        var previousStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1);
        var previousEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules = includePrevious
            ? [AnnualRule(year - 1, previousStart, previousEnd), rule]
            : [rule];

        return TimeZoneInfo.CreateCustomTimeZone(
            "YearNormalization",
            TimeSpan.FromHours(2),
            "YearNormalization",
            "Standard",
            "Daylight",
            rules);
    }

    private static TimeZoneInfo MarkerZone(
        string scenario
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        var marchStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1);
        var marchEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 1);
        var octoberStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 1);
        var octoberEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules = scenario switch
        {
            "SouthernPrevious" =>
            [
                AnnualRule(2023, octoberStart, marchEnd),
                AnnualRule(2024, marker0, marker1),
            ],
            "EndMarkerPrevious" =>
            [
                AnnualRule(2023, marchStart, marker1),
                AnnualRule(2024, marker0, octoberEnd),
            ],
            "NextBoth" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, marker0, marker1),
            ],
            "NextStart" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, marker0, marchEnd),
            ],
            "NextSouthern" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, octoberStart, marchEnd),
            ],
            "MissingNext" => [AnnualRule(2024, marchStart, marker1)],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        return TimeZoneInfo.CreateCustomTimeZone(
            "Markers",
            TimeSpan.FromHours(1),
            "Markers",
            "Standard",
            "Daylight",
            rules);
    }

    private static TimeZoneInfo.AdjustmentRule AnnualRule(
        int year,
        TimeZoneInfo.TransitionTime start,
        TimeZoneInfo.TransitionTime end
    ) => TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
        new DateTime(year, 1, 1),
        new DateTime(year, 12, 31),
        TimeSpan.FromHours(1),
        start,
        end);

    private static CalendarReferenceOracle.OffsetInterval[] CoalesceSuccessful(
        CalendarZonePartition partition
    )
    {
        var result = new List<CalendarReferenceOracle.OffsetInterval>();

        for (var index = 0; index < partition.Count; index++)
        {
            var cell = partition[index];
            GraphReadCleanup.Throw(cell.Fault);

            if (result.Count > 0
                && result[^1].Offset == cell.OffsetTicks
                && result[^1].End == cell.Start)
            {
                result[^1] = result[^1] with { End = cell.End };
            }
            else
            {
                result.Add(new CalendarReferenceOracle.OffsetInterval(cell.Start, cell.End, cell.OffsetTicks));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    private static (long Expected, long Actual)[] ObserveLiteralBoundaries(
        TimeZoneInfo zone,
        ReadOnlySpan<CalendarReferenceOracle.OffsetInterval> literal
    )
    {
        var result = new List<(long Expected, long Actual)>();

        // WHY: Witnesses come only from the independent expected intervals, never production cells.
        foreach (var interval in literal)
        {
            long[] points =
            [
                interval.Start, interval.End - 1,
                interval.Start + (interval.End - interval.Start) / 2,
            ];

            // WHY: Observe the literal endpoint and midpoint witnesses directly, retaining their explicit order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var point in points)
            {
                result.Add(
                    (interval.Offset, zone.GetUtcOffset(new DateTime(point, DateTimeKind.Utc))
                        .Ticks));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    private static void AssertNativeWitnesses(
        ReadOnlySpan<(long Expected, long Actual)> witnesses
    )
    {
        for (var index = 0; index < witnesses.Length; index++)
        {
            Assert.Equal(witnesses[index].Expected, witnesses[index].Actual);
        }
    }

    private static CalendarReferenceOracle.OffsetInterval[] CopySuccessful(
        CalendarZonePartition partition
    )
    {
        var cells = new CalendarReferenceOracle.OffsetInterval[partition.Count];

        for (var index = 0; index < cells.Length; index++)
        {
            var cell = partition[index];
            GraphReadCleanup.Throw(cell.Fault);
            cells[index] = new CalendarReferenceOracle.OffsetInterval(cell.Start, cell.End, cell.OffsetTicks);
        }

        return cells;
    }
}
