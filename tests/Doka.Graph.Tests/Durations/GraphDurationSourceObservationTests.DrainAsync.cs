namespace Doka.Graph.Tests;

public sealed partial class GraphDurationSourceObservationTests
{
    [Fact]
    public async Task DrainAsync_AbsoluteProfile_BorrowsItsInputAndOwnsOnlyProjectedOutput()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            Constant(0, 1, 1), Constant(2, 3, 2), Constant(10, 11, 3),
        ]);

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 16, TestContext.Current.CancellationToken);

        // Act
        var result = await DrainAsync(
            new GraphDurationProfileSource(profile),
            new GraphTickRange(0, 3),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.Equal(
            new GraphDurationContribution[]
            {
                new(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(1, 0, 1), BigInteger.Zero),
                new(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(2, 0, 1), BigInteger.Zero),
            },
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(3, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(3, profile.Count);
        Assert.Equal(2, final.Work(GraphObservationMetric.PreparedSectionsScanned));
        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.DurationWorkingRow)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.DurationRowsCopied));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_RawSourceAgreement_UsesActualDiscreteValues(
        bool conflict
    )
    {
        // Arrange
        var start = conflict
            ? 1
            : 0;

        var first = new GraphDurationSection.Affine(
            new GraphTimeWindow(Utc(start), Utc(start + 1)),
            TimeSpan.Zero,
            Utc(0),
            1,
            3);

        var second = new GraphDurationSection.Affine(
            new GraphTimeWindow(Utc(start), Utc(start + 1)),
            TimeSpan.Zero,
            Utc(0),
            2,
            3);

        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(first, second),
            GraphDurationContributionTests.Rule(start, start + 1, 3, 1));

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 32, TestContext.Current.CancellationToken);
        GraphDurationContribution[]? rows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            rows = (await DrainAsync(
                source,
                new GraphTickRange(start, start + 1),
                execution,
                cancellationToken: TestContext.Current.CancellationToken)).Rows);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.True(final.Work(GraphObservationMetric.DurationRowsValidated) > 0);
        Assert.True(final.Work(GraphObservationMetric.DurationAgreementChecks) > 0);

        if (conflict)
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);

            Assert.Null(rows);
        }
        else
        {
            Assert.Null(error);
            var row = Assert.Single(Assert.IsType<GraphDurationContribution[]>(rows));
            Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
            Assert.Equal(new GraphDurationFunction(0, 1, 3), row.Function);
            Assert.Equal(BigInteger.Zero, row.OriginShift);
            Assert.Equal(BigInteger.Zero, GraphDurationArithmetic.EvaluateTicks(row.Function, 0, row.OriginShift));
        }
    }

    [Fact]
    public async Task DrainAsync_CalendarMask_DoesNotResetOriginalDurationPhase()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var start = day.AddHours(9);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(9), TimeSpan.FromTicks(10)),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(10)),
                TimeSpan.FromTicks(10),
                Utc(0),
                1,
                1));

        var cuts = new ContributionCutProbe([new GraphJourneyTemporalRange(start.Ticks, start.Ticks + 4)]);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 64, TestContext.Current.CancellationToken);
        var source = new GraphRecurringDurationSource(template, rule, cuts);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(start.Ticks, start.Ticks + 10),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new GraphJourneyTemporalRange(start.Ticks + 4, start.Ticks + 10), row.Domain);
        Assert.Equal(new BigInteger(start.Ticks), row.OriginShift);
        Assert.Equal(new GraphDurationFunction(10, 1, 1), row.Function);
        Assert.Equal(
            new BigInteger(14),
            GraphDurationArithmetic.EvaluateTicks(row.Function, start.Ticks + 4, row.OriginShift));

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        Assert.Equal(1, final.Work(GraphObservationMetric.ClockPartnersComposed));
        Assert.Equal(1, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(1, final.Work(GraphObservationMetric.PreparedSectionsScanned));
        Assert.True(
            final.Capacity(GraphObservationStorage.DurationRows)
                .Peak
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.CalendarPending)
                .Peak
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.CalendarOccurrence)
                .Peak
            >= 2);

        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
    }

    [Fact]
    public async Task DrainAsync_WideRawCoefficient_ReportsSignedEncodingWidth()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(1)),
                    TimeSpan.FromTicks(long.MaxValue),
                    Utc(0),
                    1,
                    long.MaxValue)),
            GraphDurationContributionTests.Rule(0, 1, 2, 1));

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 16, TestContext.Current.CancellationToken);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 1),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
        Assert.Equal(new GraphDurationFunction((Int128)long.MaxValue * long.MaxValue, 1, long.MaxValue), row.Function);
        Assert.Equal(BigInteger.Zero, row.OriginShift);
        Assert.Equal(
            16,
            final.Magnitude(GraphObservationNumeric.DurationCoefficient)
                .MaximumSignedBytes);

        Assert.True(
            final.Magnitude(GraphObservationNumeric.DurationCoefficient)
                .Observations
            >= 3);

        Assert.True(result.Coverage.IsComplete);
    }
}
