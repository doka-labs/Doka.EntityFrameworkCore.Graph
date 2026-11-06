namespace Doka.Graph.Tests;

public sealed class CalendarClockGapTests
{
    [Fact]
    public void GAP001ExplicitSkipProducesNoBoundary()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 3, 29, 2, 30, 0),
            new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Empty(actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockGap.ShiftForward, 30, "GAP002")]
    [InlineData(GraphClockGap.FirstValidAfter, 0, "GAP003")]
    public void ExplicitReplacementPreservesItsOwnMeaning(
        GraphClockGap policy,
        int expectedMinute,
        string caseId
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);
        var expected = new DateTime(
            2026,
            3,
            29,
            1,
            expectedMinute,
            0,
            DateTimeKind.Utc).Ticks;

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 3, 29, 2, 30, 0),
            new GraphClockResolution(policy, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(new[] { expected }, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GAP004ExplicitGapErrorRetainsDistinctReason()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                new DateTime(2026, 3, 29, 2, 30, 0),
                new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.NonexistentLocalTime, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GAP005ThirtyMinuteGapUsesActualWidth()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal(60, 30));
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 3, 29, 2, 10, 0),
            new GraphClockResolution(GraphClockGap.ShiftForward, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    3,
                    29,
                    1,
                    10,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockGap.SkipOccurrence)]
    [InlineData(GraphClockGap.ShiftForward)]
    [InlineData(GraphClockGap.FirstValidAfter)]
    [InlineData(GraphClockGap.Error)]
    public void GAP006UniqueClockIgnoresGapPolicy(
        GraphClockGap policy
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 3, 29, 4, 30, 0),
            new GraphClockResolution(policy, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    3,
                    29,
                    2,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GAP007ResolvingAGapDoesNotChangeTheFollowingLocalPatternClock()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);
        var policy = new GraphClockResolution(GraphClockGap.ShiftForward, GraphClockFold.Both);

        // Act
        var missing = resolver.Resolve(
            new DateTime(2026, 3, 29, 2, 30, 0),
            policy,
            TestContext.Current.CancellationToken);

        missing.Dispose();
        var next = resolver.Resolve(new DateTime(2026, 3, 30, 2, 30, 0), policy, TestContext.Current.CancellationToken);
        var actual = CalendarReferenceOracle.Copy(next);
        next.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    3,
                    30,
                    0,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(
        "Pacific/Apia",
        2011,
        12,
        30,
        12,
        0,
        2011,
        12,
        31,
        12,
        0)]
    [InlineData(
        "Asia/Kathmandu",
        1986,
        1,
        1,
        0,
        5,
        1986,
        1,
        1,
        0,
        20)]
    [InlineData(
        "Australia/Lord_Howe",
        2026,
        10,
        4,
        2,
        10,
        2026,
        10,
        4,
        2,
        40)]
    public void NamedZoneGapsUseActualUtcImagesIncludingNonDaylightBaseChanges(
        string zoneId,
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int expectedYear,
        int expectedMonth,
        int expectedDay,
        int expectedHour,
        int expectedMinute
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(zoneId);
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);
        var expected = new DateTime(expectedYear, expectedMonth, expectedDay, expectedHour, expectedMinute, 0);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(year, month, day, hour, minute, 0),
            new GraphClockResolution(GraphClockGap.ShiftForward, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = snapshot.ToLocal(new DateTime(candidates[0], DateTimeKind.Utc));
        candidates.Dispose();

        // Assert
        Assert.Equal(expected, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(60, false)]
    [InlineData(-60, true)]
    public void RangeMissingInverseCannotBeHiddenBySkip(
        int minutes,
        bool maximum
    )
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone("Axis", TimeSpan.FromMinutes(minutes), "Axis", "Axis");
        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);
        var local = DateTime.SpecifyKind(
            maximum
                ? DateTime.MaxValue
                : DateTime.MinValue,
            DateTimeKind.Unspecified);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                local,
                new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Both),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.ClockRange, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void LiteralShiftIntoAnotherGapReportsRangeInsteadOfApplyingPolicyAgain()
    {
        // Arrange
        var origin = new DateTime(
            2026,
            6,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc).Ticks;

        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Steps(origin, origin + 5, 0, 10, 30));
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                new DateTime(origin + 8),
                new GraphClockResolution(GraphClockGap.ShiftForward, GraphClockFold.Both),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.ClockRange, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
