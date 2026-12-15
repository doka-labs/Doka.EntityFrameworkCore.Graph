namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>DJO-01: ordinary terminals retain no collector and preserve their literal two-hop answer.</summary>
    [Theory]
    [InlineData((int)GraphJourneyObjective.Existence)]
    [InlineData((int)GraphJourneyObjective.Any)]
    [InlineData((int)GraphJourneyObjective.EarliestArrival)]
    [InlineData((int)GraphJourneyObjective.Fastest)]
    public async Task ExecuteAsync_DefaultTerminals_RemainUnobserved(
        int objectiveValue
    )
    {
        // Arrange
        var objective = (GraphJourneyObjective)objectiveValue;
        var source = TwoHop();
        var request = Exact(objective);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Null(source.LastExecution.Observations);
        Assert.Equal(2, source.JourneyInspectCalls);
        AssertTwoHopResult(result, objective);
    }

    /// <summary>DJO-02: the real recurrence producer and complete terminals share one observed owner program.</summary>
    [Theory]
    [InlineData((int)GraphJourneyObjective.Existence)]
    [InlineData((int)GraphJourneyObjective.Any)]
    [InlineData((int)GraphJourneyObjective.EarliestArrival)]
    [InlineData((int)GraphJourneyObjective.Fastest)]
    public async Task ExecuteAsync_CompleteObservedTerminals_ExposeActualOwnerProgram(
        int objectiveValue
    )
    {
        // Arrange
        var objective = (GraphJourneyObjective)objectiveValue;
        var available = new AvailabilityRecorder(
            new GraphRecurrenceAvailabilitySource(GraphDurationContributionTests.Rule(0, 10, 20, 1)));

        var source = TwoHop(available);
        var request = Exact(objective);
        var diagnostics = Observed();
        var graph = TwoHopLiteral();
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Act
        var result = await Traversal(source, diagnostics)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, available.LiveCursors);
        Assert.Equal(2, source.JourneyInspectCalls);
        AssertTwoHopResult(result, objective);
        AssertOwnerProgramAcquisitions(final);
        Assert.Equal(GraphJourneyOwnershipBoundary.BeforeCleanup, diagnostics.LastOwnership.Boundary);

        if (objective is GraphJourneyObjective.Existence)
        {
            Assert.Equal(
                0,
                final.Role(GraphRetainedRole.TimedOutputStep)
                    .Acquired);

            Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
        }
        else
        {
            Assert.NotNull(expected);

            if (objective is GraphJourneyObjective.Any)
            {
                GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, result.Journey!);
            }
            else
            {
                GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, result.Journey!);
            }

            Assert.Equal(
                2,
                final.Role(GraphRetainedRole.TimedOutputStep)
                    .Acquired);

            Assert.Equal(2, final.Work(GraphObservationMetric.OutputStepsConstructed));
            Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsCleared));
        }
    }

    /// <summary>DJO-03: empty actual edge input proves a negative without an invented examination or output.</summary>
    [Fact]
    public async Task ExecuteAsync_ProvedNegative_CountsOnlyActualEof()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>([Node("S"), Node("T")], []);
        var diagnostics = Observed();

        // Act
        var result = await Traversal(source, diagnostics)
            .ExecuteAsync(
                "S",
                "T",
                Exact(),
                options: Measured(0),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
        Assert.Equal(0, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceOpens));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceReads));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceEofs));
        Assert.Equal(0, final.Work(GraphObservationMetric.EdgeRowsReturned));
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);
    }

    /// <summary>DJO-04: actual UTC duration and cut producers preserve phase under one fused examination.</summary>
    [Fact]
    public async Task ExecuteAsync_ActualRecurringDurationAndCuts_ShareTheFusedCredit()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 10, 20, 1);
        var cutProbe = new ContributionCutProbe([new GraphJourneyTemporalRange(0, 2)]);
        var cuts = new AvailabilityRecorder(cutProbe);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(1), Utc(0), 1, 2));

        var duration = new GraphRecurringDurationSource(template, rule, cuts);
        var target = new AvailabilityRecorder(new JourneyLiteralAvailability([new GraphJourneyTemporalRange(4, 5)]));
        var availability = new AvailabilityRecorder(new GraphRecurrenceAvailabilitySource(rule, cuts));
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration, Availability: availability)]);

        var diagnostics = Observed();
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            latestFirstDeparture: Utc(2),
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T", [new JourneyOracleWindow(4, 5)])],
            [
                new JourneyOracleEdge(
                    11,
                    "S",
                    "T",
                    [new JourneyOracleWindow(2, 10)],
                    [new JourneyOracleSection(new JourneyOracleWindow(2, 10), 2, 1, 2)]),
            ]);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Act
        var result = await Traversal(source, diagnostics)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(1),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(cuts.OpenCalls, cutProbe.DisposeCalls);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, availability.LiveCursors);
        Assert.NotNull(result.Journey);
        var step = Assert.Single(result.Journey);
        Assert.Equal(11, step.Edge.Key);
        Assert.Equal(2, step.DepartureUtc.Ticks);
        Assert.Equal(4, step.ArrivalUtc.Ticks);
        Assert.Equal(2, step.Duration.Ticks);
        Assert.Equal(0, result.Journey.TotalWaiting.Ticks);
        Assert.NotNull(expected);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, result.Journey);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.True(final.Work(GraphObservationMetric.CutsCopied) > 0);
        Assert.True(final.Work(GraphObservationMetric.PreparedSectionsScanned) > 0);
        Assert.True(final.Work(GraphObservationMetric.DurationRowsCopied) > 0);
        Assert.True(final.Work(GraphObservationMetric.DurationSourceReads) > 0);
        Assert.True(
            final.Work(GraphObservationMetric.AvailabilitySourceOpens) > availability.OpenCalls + target.OpenCalls);

        Assert.Equal(
            final.Work(GraphObservationMetric.ProjectionRowsCommitted),
            final.Work(GraphObservationMetric.ProjectionRowsCopied));
    }

    /// <summary>DJO-05: detached range work retains its own ticket, lazy queue and real target-tail owners.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_DetachedWideFamily_OwnsTicketAndLazyHelper(
        bool certified
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target = new AvailabilityRecorder(
            new JourneyLiteralAvailability(
                certified
                    ? [new GraphJourneyTemporalRange(0, k + 10)]
                    : [new GraphJourneyTemporalRange(0, k), new GraphJourneyTemporalRange(k, k + 10)]));

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var diagnostics = Observed();
        var request = new GraphJourneyRequest(
            Utc(maximum),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            certified
                ? GraphJourneyObjective.Fastest
                : GraphJourneyObjective.Any);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source, diagnostics)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.True(
            final.Role(GraphRetainedRole.TemporalContinuation)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.AgendaTicket)
                .Acquired
            > 0);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.TailProofOwner)
                .Acquired);

        Assert.True(
            final.Role(GraphRetainedRole.SourceCursor)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.TailWindowRow)
                .Acquired
            > 0);

        Assert.Equal(1, diagnostics.BoundaryQueuesCreated);
        Assert.True(
            final.Capacity(
                    certified
                        ? GraphObservationStorage.OrderedAgenda
                        : GraphObservationStorage.FairAgenda)
                .Peak
            > 0);

        Assert.True(target.DedicatedTailOpens > 0);
        Assert.True(
            final.Capacity(GraphObservationStorage.TargetTailRows)
                .Peak
            > 0);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);
    }

    private static void AssertOwnerProgramAcquisitions(
        GraphExecutionObservations.Snapshot final
    )
    {
        Assert.True(
            final.Role(GraphRetainedRole.LabelPayload)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.StateKeyEntry)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.StateWork)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.DiscoveryWork)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.DepartureWork)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.IntervalWork)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.AgendaTicket)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.TemporalContinuation)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.DominanceBucket)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.DominanceEntry)
                .Acquired
            > 0);

        Assert.True(final.Work(GraphObservationMetric.AvailabilitySourceReads) > 0);
        Assert.True(final.Work(GraphObservationMetric.AvailabilityRowsCopied) > 0);
        Assert.True(
            final.Capacity(GraphObservationStorage.ArenaSlots)
                .Peak
            > 0);
    }
}
