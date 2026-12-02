namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceObservationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_Connected_UnionDoesNotPretendToEnumerateOriginalUtcPositions(
        bool connected
    )
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(
            0,
            connected
                ? 4
                : 1,
            2,
            3);

        var source = new GraphRecurrenceAvailabilitySource(rule);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 8),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(
            connected
                ? [new GraphJourneyTemporalRange(0, 8)]
                :
                [
                    new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(2, 3),
                    new GraphJourneyTemporalRange(4, 5),
                ],
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(8, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(
            connected
                ? 0
                : 3,
            final.Work(GraphObservationMetric.UtcPositionsSelected));

        Assert.Equal(
            connected
                ? 1
                : 3,
            final.Work(GraphObservationMetric.AvailabilityWindowsScanned));

        Assert.Equal(
            connected
                ? 1
                : 3,
            final.Work(GraphObservationMetric.ProjectionRowsCopied));

        Assert.Equal(0, execution.ExaminedTransitions);
    }

    [Fact]
    public async Task DrainAsync_TrueCutNormalization_ExposesIndependentCopyAndScratchOwners()
    {
        // Arrange
        var cuts = new ContributionCutProbe(
        [
            new GraphJourneyTemporalRange(3, 5), new GraphJourneyTemporalRange(2, 3),
            new GraphJourneyTemporalRange(2, 4),
        ]);

        var source = new GraphRecurrenceAvailabilitySource(GraphDurationContributionTests.Rule(0, 8, 10, 1), cuts);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 8),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(new GraphJourneyTemporalRange[] { new(0, 2), new(5, 8) }, result.Rows);
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(3, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(3, final.Work(GraphObservationMetric.CutsSorted));
        Assert.Equal(2, final.Work(GraphObservationMetric.CutsMerged));
        Assert.Equal(
            3,
            final.Role(GraphRetainedRole.CutRow)
                .Peak);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.Scratch)
                .Acquired);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.Scratch)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceOpens));
        Assert.Equal(4, final.Work(GraphObservationMetric.AvailabilitySourceReads));
        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
        Assert.Equal(3, final.Work(GraphObservationMetric.AvailabilityRowsReturned));
        Assert.Equal(5, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.True(final.ObservedPeak >= 9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_ActualClockGapPolicy_ReleasesItsPartitionBeforeReturning(
        bool skip
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = ClockRule(
            day,
            skip
                ? GraphClockGap.SkipOccurrence
                : GraphClockGap.ShiftForward);

        var source = new GraphRecurrenceAvailabilitySource(rule);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.True(result.Coverage.IsComplete);
        Assert.True(
            final.Role(GraphRetainedRole.ZoneCut)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.ZoneCell)
                .Acquired
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.ZoneCuts)
                .Peak
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.ZoneCells)
                .Peak
            > 0);

        Assert.True(final.Work(GraphObservationMetric.ZoneCellsCreated) > 0);
        Assert.Equal(
            skip
                ? 1
                : 2,
            final.Work(GraphObservationMetric.ClockInversions));

        Assert.Equal(
            skip
                ? 0
                : 1,
            final.Work(GraphObservationMetric.ClockPartnersComposed));

        if (skip)
        {
            Assert.Empty(result.Rows);
            Assert.Equal(
                0,
                final.Role(GraphRetainedRole.ClockCandidate)
                    .Acquired);

            Assert.Equal(0, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        }
        else
        {
            Assert.Equal(
                new GraphJourneyTemporalRange(
                    CalendarTestFixtures.Utc(2026, 3, 29, 1, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 3, 29, 1, 25)
                        .Ticks),
                Assert.Single(result.Rows));

            Assert.True(
                final.Role(GraphRetainedRole.ClockCandidate)
                    .Acquired
                > 0);

            Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        }
    }

    [Fact]
    public async Task DrainAsync_FoldPartners_ShareOneAcceptedLogicalOccurrence()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var source = new GraphRecurrenceAvailabilitySource(ClockRule(day, GraphClockGap.Error, GraphClockFold.Both));
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(
            new GraphJourneyTemporalRange[]
            {
                new(
                    CalendarTestFixtures.Utc(2026, 10, 25, 0, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 10, 25, 0, 25)
                        .Ticks),
                new(
                    CalendarTestFixtures.Utc(2026, 10, 25, 1, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 10, 25, 1, 25)
                        .Ticks),
            },
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarPositionsExamined));
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        Assert.Equal(2, final.Work(GraphObservationMetric.ClockPartnersComposed));
        Assert.Equal(2, final.Work(GraphObservationMetric.ClockCandidatesComposed));
        Assert.Equal(
            4,
            final.Role(GraphRetainedRole.CalendarOccurrence)
                .Peak);

        Assert.True(
            final.Capacity(GraphObservationStorage.CalendarPending)
                .Peak
            >= 2);

        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
    }
}
