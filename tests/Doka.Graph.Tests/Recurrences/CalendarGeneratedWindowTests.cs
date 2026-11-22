namespace Doka.Graph.Tests;

public sealed class CalendarGeneratedWindowTests
{
    [Theory]
    [InlineData("CW007", GraphClockGap.FirstValidAfter, 130, 160, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("GW001", GraphClockGap.FirstValidAfter, 130, 160, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("GW002", GraphClockGap.FirstValidAfter, 130, 160, GraphGeneratedWindowPolicy.Error, 12)]
    [InlineData("CW003", GraphClockGap.ShiftForward, 150, 195, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("GW003", GraphClockGap.ShiftForward, 150, 195, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("GW004", GraphClockGap.ShiftForward, 150, 195, GraphGeneratedWindowPolicy.Error, 13)]
    [InlineData("CP010", GraphClockGap.FirstValidAfter, 130, 160, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("CP010", GraphClockGap.FirstValidAfter, 130, 160, GraphGeneratedWindowPolicy.Error, 12)]
    [InlineData("CP011", GraphClockGap.ShiftForward, 150, 195, GraphGeneratedWindowPolicy.SkipOccurrence, -1)]
    [InlineData("CP011", GraphClockGap.ShiftForward, 150, 195, GraphGeneratedWindowPolicy.Error, 13)]
    public void Compose_EmptyAndReversedSelectedWindows_HaveDistinctExplicitResponses(
        string caseId,
        GraphClockGap gap,
        int start,
        int end,
        GraphGeneratedWindowPolicy policy,
        int expectedReason
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            new GraphCalendarWindow.LocalBoundaries(TimeSpan.FromMinutes(start), TimeSpan.FromMinutes(end), 0),
            gap: gap,
            generated: policy);

        GraphTickRange[]? result = null;

        // Act
        var failure = Record.Exception(() => result = CalendarTestFixtures.Compose(
            rule,
            CalendarTestFixtures.Local(2026, 3, 29),
            scope));

        // Assert
        Assert.NotEmpty(caseId);

        if (expectedReason < 0)
        {
            Assert.Null(failure);
            Assert.Empty(Assert.IsType<GraphTickRange[]>(result));
        }
        else
        {
            Assert.Equal(
                (GraphRecurrenceFailureReason)expectedReason,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }

        Assert.Equal(0, scope.RetainedRecords);
    }

    [Theory]
    [InlineData("GW005", false, GraphGeneratedWindowPolicy.SkipOccurrence, 60, 75)]
    [InlineData("GW005", false, GraphGeneratedWindowPolicy.Error, 60, 75)]
    [InlineData("GW006", true, GraphGeneratedWindowPolicy.SkipOccurrence, 90, 135)]
    [InlineData("GW006", true, GraphGeneratedWindowPolicy.Error, 90, 135)]
    public void Compose_PositiveSelectedWindows_AreNeverOmittedByGeneratedWindowPolicy(
        string caseId,
        bool duration,
        GraphGeneratedWindowPolicy policy,
        int start,
        int end
    )
    {
        // Arrange
        GraphCalendarWindow window = duration
            ? new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(150), TimeSpan.FromMinutes(45))
            : CalendarTestFixtures.Boundaries(2, 30, 3, 15);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            window,
            gap: duration
                ? GraphClockGap.ShiftForward
                : GraphClockGap.FirstValidAfter,
            generated: policy);

        var midnight = CalendarTestFixtures.Utc(2026, 3, 29);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 29));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(midnight.AddMinutes(start), midnight.AddMinutes(end)),
            Assert.Single(result));
    }

    [Fact]
    public async Task DrainAsync_GW007OnlyTheUnusablePosition_IsOmittedAndTheNextDateDoesNotDrift()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 28),
            CalendarTestFixtures.Boundaries(2, 10, 2, 40),
            gap: GraphClockGap.FirstValidAfter,
            generated: GraphGeneratedWindowPolicy.SkipOccurrence);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 3, 28), CalendarTestFixtures.Utc(2026, 3, 31)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 28, 1, 10),
                    CalendarTestFixtures.Utc(2026, 3, 28, 1, 40)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 30, 0, 10),
                    CalendarTestFixtures.Utc(2026, 3, 30, 0, 40)),
            },
            result.Ranges);

        Assert.True(result.Coverage.IsComplete);
    }

    [Theory]
    [InlineData("GW008", false)]
    [InlineData("CF008", true)]
    public void Compose_GeneratedOmission_DoesNotConcealGapOrFoldResolutionFailure(
        string caseId,
        bool fold
    )
    {
        // Arrange
        var date = fold
            ? CalendarTestFixtures.Local(2026, 10, 25)
            : CalendarTestFixtures.Local(2026, 3, 29);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            DateTime.SpecifyKind(date, DateTimeKind.Utc),
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(150), TimeSpan.FromMinutes(15)),
            fold: GraphClockFold.Error,
            generated: GraphGeneratedWindowPolicy.SkipOccurrence);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Compose(rule, date));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            fold
                ? GraphRecurrenceFailureReason.AmbiguousLocalTime
                : GraphRecurrenceFailureReason.NonexistentLocalTime,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NormalizeWindow_Gw009CoreExplicitUtcInput_StillRejectsNonpositiveWindows(
        long end
    )
    {
        // Arrange
        var input = new GraphTimeWindow(
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures
                .Utc(2026, 1, 1)
                .AddTicks(end));

        // Act
        var failure = Record.Exception(() => GraphTimePolicy.Ticks.NormalizeWindow(input));

        // Assert
        Assert.IsType<GraphTimeException>(failure);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Prepare_Gw010IncompleteOrInvalidDefinition_CannotBecomeAnOmittedOccurrence(
        int form
    )
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "UTC",
            CalendarTestFixtures.Utc(2026, 1, 1),
            new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromMinutes(1)),
            new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.SkipOccurrence);

        raw = form switch
        {
            0 => raw with { Window = null! },
            1 => raw with { TimeZoneId = "Calendar-zone-that-does-not-exist" },
            _ => raw with { Window = new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.Zero) },
        };

        // Act
        var failure = Record.Exception(() => CalendarRecurrencePreparation.Prepare(raw));

        // Assert
        switch (form)
        {
            case 0:
                Assert.IsType<ArgumentNullException>(failure);

                break;
            case 1:
                Assert.IsType<TimeZoneNotFoundException>(failure);

                break;
            default:
                Assert.Equal(
                    GraphRecurrenceFailureReason.InvalidCalendarWindow,
                    Assert.IsType<GraphRecurrenceException>(failure)
                        .Reason);

                break;
        }
    }

    [Fact]
    public void Compose_Gw011NeededOutOfAxisLocalBoundary_IsNeverSkipped()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0, 1),
            generated: GraphGeneratedWindowPolicy.SkipOccurrence);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Compose(rule, new DateTime(9999, 12, 31)));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.ClockRange,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Fact]
    public void Prepare_Gw011ExplicitStrictStoredPrecisionFailure_RemainsVisible()
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "UTC",
            CalendarTestFixtures
                .Utc(2026, 1, 1)
                .AddTicks(1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.SkipOccurrence);

        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(
            raw,
            CalendarTestFixtures.UtcZone(),
            policy));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.PrecisionLoss,
            Assert.IsType<GraphTimeException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Prepare_MissingCalendarRequirements_HaveTheirExactArgumentFailure(
        int form
    )
    {
        // Arrange
        var raw = CalendarTestFixtures.Raw();
        raw = form switch
        {
            0 => raw with { Pattern = null! },
            1 => raw with { Window = null! },
            2 => raw with { ClockResolution = null! },
            3 => raw with { TimeZoneId = null! },
            _ => raw with { TimeZoneId = string.Empty },
        };

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        if (form == 4)
        {
            Assert.IsType<ArgumentException>(failure);
        }
        else
        {
            Assert.IsType<ArgumentNullException>(failure);
        }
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
    public void Prepare_MalformedWindowClocksOffsetsAnd_FormsHaveTheExactDefinitionFailure(
        int form
    )
    {
        // Arrange
        GraphCalendarWindow window = form switch
        {
            0 => new GraphCalendarWindow.StartWithDuration(TimeSpan.FromTicks(-1), TimeSpan.FromHours(1)),
            1 => new GraphCalendarWindow.StartWithDuration(TimeSpan.FromDays(1), TimeSpan.FromHours(1)),
            2 => new GraphCalendarWindow.LocalBoundaries(TimeSpan.FromTicks(-1), TimeSpan.FromHours(1), 0),
            3 => new GraphCalendarWindow.LocalBoundaries(TimeSpan.FromDays(1), TimeSpan.FromHours(1), 0),
            4 => new GraphCalendarWindow.LocalBoundaries(TimeSpan.Zero, TimeSpan.FromTicks(-1), 0),
            5 => new GraphCalendarWindow.LocalBoundaries(TimeSpan.Zero, TimeSpan.FromDays(1), 0),
            6 => new GraphCalendarWindow.LocalBoundaries(TimeSpan.Zero, TimeSpan.FromHours(1), -1),
            7 => new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.Zero),
            8 => new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromTicks(-1)),
            _ => new UnknownWindow(),
        };

        var raw = CalendarTestFixtures.Raw() with { Window = window };

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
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
    public void Prepare_MissingAndUnknownPolicies_HaveTheExactClockPolicyFailure(
        int form
    )
    {
        // Arrange
        var raw = CalendarTestFixtures.Raw();
        raw = form switch
        {
            0 => raw with
            {
                ClockResolution = new GraphClockResolution(GraphClockGap.Unspecified, GraphClockFold.Earlier),
            },
            1 => raw with { ClockResolution = new GraphClockResolution((GraphClockGap)99, GraphClockFold.Earlier) },
            2 => raw with
            {
                ClockResolution = new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Unspecified),
            },
            3 => raw with { ClockResolution = new GraphClockResolution(GraphClockGap.Error, (GraphClockFold)99) },
            4 => raw with
            {
                Window = CalendarTestFixtures.Boundaries(9, 0, 10, 0, pairing: GraphBoundaryPairing.Unspecified),
            },
            5 => raw with { Window = CalendarTestFixtures.Boundaries(9, 0, 10, 0, pairing: (GraphBoundaryPairing)99) },
            6 => raw with { GeneratedWindowPolicy = GraphGeneratedWindowPolicy.Unspecified },
            _ => raw with { GeneratedWindowPolicy = (GraphGeneratedWindowPolicy)99 },
        };

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidClockPolicy,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    private sealed record UnknownWindow : GraphCalendarWindow;
}
