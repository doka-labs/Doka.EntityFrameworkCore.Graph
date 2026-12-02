namespace Doka.Graph.Tests;

public sealed partial class CalendarZonePartitionTests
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
        List<(long Start, long End, long Offset)> observed = [];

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
}
