namespace Doka.Graph.Tests;

public sealed partial class CalendarZonePartitionTests
{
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

        List<(long Label, long Actual)> observations = [];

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

        List<(long Expected, long Actual)> points = [];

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
}
