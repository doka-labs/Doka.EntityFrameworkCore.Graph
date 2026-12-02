namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
    [Fact]
    public async Task RunModesAsync_LargerFiniteDag_CompletesTheLiteralLayeredOptimum()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.LayeredDag();
        using var reduced = GraphJourneyFootprintFixtures.LayeredDag();
        using var unobserved = GraphJourneyFootprintFixtures.LayeredDag();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];

        // Act
        var runs = await RunModesAsync(scenes, TestContext.Current.CancellationToken);

        // Assert
        AssertTerminalsAndWrite("FP01", scenes, runs);
        Assert.Equal(130, reference.Input.Nodes);
        Assert.Equal(504, reference.Input.Edges);
    }

    [Fact]
    public async Task RunModesAsync_No_WaitAntichainRecordsUnhelpfulDominanceOverhead()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.NoWaitAntichain();
        using var reduced = GraphJourneyFootprintFixtures.NoWaitAntichain();
        using var unobserved = GraphJourneyFootprintFixtures.NoWaitAntichain();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];

        // Act
        var runs = await RunModesAsync(scenes, TestContext.Current.CancellationToken);

        // Assert
        AssertTerminalsAndWrite("FP03", scenes, runs);
        Assert.Equal(TimeSpan.Zero, reference.Request.MaximumTotalWait);
        Assert.Equal(128, reference.Input.Nodes);
        Assert.Equal(250, reference.Input.Edges);
    }

    [Fact]
    public async Task RunModesAsync_UtcRecurringProducer_ReportsCutsAndOriginalAffinePhase()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.UtcRecurringPhase();
        using var reduced = GraphJourneyFootprintFixtures.UtcRecurringPhase();
        using var unobserved = GraphJourneyFootprintFixtures.UtcRecurringPhase();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];

        // Act
        var runs = await RunModesAsync(scenes, TestContext.Current.CancellationToken);

        // Assert
        AssertTerminalsAndWrite("FP04", scenes, runs);
        Assert.Equal(3, reference.Input.TemplateSections);
        Assert.Equal(66, reference.Input.RawCuts);
        Assert.Equal(64, reference.Input.OccurrencesPerRule);

        for (var index = 0; index < 2; index++)
        {
            var snapshot = runs[index].Diagnostics.Snapshot!;
            Assert.True(snapshot.Work(GraphObservationMetric.UtcPositionsSelected) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.CutsCopied) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.CutsSorted) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.DurationRowsValidated) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.DurationSourceOpens) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.AvailabilitySourceOpens) > 0);
        }
    }

    [Fact]
    public async Task RunModesAsync_CalendarGapAndFoldPartnerProducers_RetainLiteralSchedule()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.CalendarGapAndFold();
        using var reduced = GraphJourneyFootprintFixtures.CalendarGapAndFold();
        using var unobserved = GraphJourneyFootprintFixtures.CalendarGapAndFold();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];

        // Act
        var runs = await RunModesAsync(scenes, TestContext.Current.CancellationToken);

        // Assert
        AssertTerminalsAndWrite("FP05", scenes, runs);
        Assert.Equal(1, reference.Input.ZoneRules);
        Assert.Equal(2, reference.Input.ZoneOffsets);
        Assert.Equal(2, reference.Input.CalendarRules);

        for (var index = 0; index < 2; index++)
        {
            var snapshot = runs[index].Diagnostics.Snapshot!;
            Assert.True(
                snapshot.Role(GraphRetainedRole.ZoneCut)
                    .Acquired
                > 0);

            Assert.True(
                snapshot.Role(GraphRetainedRole.ZoneCell)
                    .Acquired
                > 0);

            Assert.True(snapshot.Work(GraphObservationMetric.ClockPartnersComposed) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.CalendarOccurrencesAccepted) > 0);
            Assert.True(snapshot.Work(GraphObservationMetric.DurationSourceOpens) > 0);
        }
    }
}
