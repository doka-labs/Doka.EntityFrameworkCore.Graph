namespace Doka.Graph.Tests;

public sealed class CalendarClockFoldTests
{
    /// <summary>Invalid policies are rejected before an ambiguous clock boundary owns any candidates.</summary>
    /// <param name="fold">The missing or unknown fold strategy.</param>
    [Theory]
    [InlineData(GraphClockFold.Unspecified)]
    [InlineData((GraphClockFold)99)]
    public void Resolve_InvalidFoldPolicy_IsRejectedBeforeResolvingAnAmbiguousBoundary(
        GraphClockFold fold
    )
    {
        // Arrange
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(
            CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal()),
            execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                new DateTime(2026, 10, 25, 2, 30, 0),
                new GraphClockResolution(GraphClockGap.Error, fold),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.InvalidClockPolicy, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockFold.Earlier, 0, "CF001")]
    [InlineData(GraphClockFold.Later, 1, "CF002")]
    public void Resolve_ExplicitFoldSelection_UsesUtcOrder(
        GraphClockFold fold,
        int utcHour,
        string caseId
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 10, 25, 2, 30, 0),
            new GraphClockResolution(GraphClockGap.Error, fold),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    10,
                    25,
                    utcHour,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Resolve_Cf003Both_RetainsExactlyTwoUtcOrderedCandidates()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 10, 25, 2, 30, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        var retained = execution.RetainedRecords;
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    10,
                    25,
                    0,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
                new DateTime(
                    2026,
                    10,
                    25,
                    1,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(2, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Resolve_CF004Error_RejectsOnlyTheRequiredAmbiguousClockValue()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                new DateTime(2026, 10, 25, 2, 30, 0),
                new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Error),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.AmbiguousLocalTime, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockFold.Earlier)]
    [InlineData(GraphClockFold.Later)]
    [InlineData(GraphClockFold.Both)]
    [InlineData(GraphClockFold.Error)]
    public void Resolve_Cf005UniqueTime_IsPreservedForEveryFoldPolicy(
        GraphClockFold fold
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 10, 25, 1, 30, 0),
            new GraphClockResolution(GraphClockGap.Error, fold),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    10,
                    24,
                    23,
                    30,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Resolve_Cf006ThirtyMinuteFold_HasNoHourAssumption()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal(90, 30));
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);

        // Act
        var candidates = resolver.Resolve(
            new DateTime(2026, 10, 25, 2, 45, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                new DateTime(
                    2026,
                    10,
                    25,
                    0,
                    45,
                    0,
                    DateTimeKind.Utc).Ticks,
                new DateTime(
                    2026,
                    10,
                    25,
                    1,
                    15,
                    0,
                    DateTimeKind.Utc).Ticks,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Create_Cf009InlineCandidateSelection_IsIndependentOfOfferedOrder(
        bool reversed,
        bool later
    )
    {
        // Arrange
        var execution = CalendarReferenceOracle.Scope();
        var earlierUtc = new DateTime(
            2026,
            10,
            25,
            0,
            30,
            0,
            DateTimeKind.Utc).Ticks;

        var laterUtc = new DateTime(
            2026,
            10,
            25,
            1,
            30,
            0,
            DateTimeKind.Utc).Ticks;

        // Act
        var candidates = CalendarClockCandidates.Create(
            execution,
            reversed
                ? laterUtc
                : earlierUtc,
            reversed
                ? earlierUtc
                : laterUtc);

        candidates.Select(later);
        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(
            new[]
            {
                later
                    ? laterUtc
                    : earlierUtc,
            },
            actual);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData("2026-10-25T01:59:59.9999999", "2026-10-24T23:59:59.9999999Z", null)]
    [InlineData("2026-10-25T02:00:00.0000000", "2026-10-25T00:00:00.0000000Z", "2026-10-25T01:00:00.0000000Z")]
    [InlineData("2026-10-25T02:00:00.0000001", "2026-10-25T00:00:00.0000001Z", "2026-10-25T01:00:00.0000001Z")]
    [InlineData("2026-10-25T02:30:00.0000000", "2026-10-25T00:30:00.0000000Z", "2026-10-25T01:30:00.0000000Z")]
    [InlineData("2026-10-25T02:59:59.9999999", "2026-10-25T00:59:59.9999999Z", "2026-10-25T01:59:59.9999999Z")]
    [InlineData("2026-10-25T03:00:00.0000000", "2026-10-25T02:00:00.0000000Z", null)]
    [InlineData("2026-10-25T03:00:00.0000001", "2026-10-25T02:00:00.0000001Z", null)]
    public void Resolve_NamedBerlinFold_MatchesLiteralUtcEndpointsAndAdjacentTicks(
        string localClock,
        string firstUtc,
        string? secondUtc
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture("Europe/Berlin");
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(snapshot, execution);
        var local = DateTime.Parse(localClock, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var first = DateTime.Parse(firstUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            .Ticks;

        long[] expected = secondUtc is null
            ? [first]
            :
            [
                first, DateTime.Parse(secondUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                    .Ticks,
            ];

        // Act
        var candidates = resolver.Resolve(
            local,
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
            TestContext.Current.CancellationToken);

        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(expected, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
