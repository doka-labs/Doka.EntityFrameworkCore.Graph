using System.Text.Json;

namespace Doka.Graph.Tests;

/// <summary>Exercises actual journey owners and failures with explicitly requested operation observations.</summary>
public sealed class GraphJourneyObservationTests
{
    private readonly ITestOutputHelper _output;

    public GraphJourneyObservationTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>DJO-01: ordinary terminals retain no collector and preserve their literal two-hop answer.</summary>
    [Theory]
    [InlineData((int)GraphJourneyObjective.Existence)]
    [InlineData((int)GraphJourneyObjective.Any)]
    [InlineData((int)GraphJourneyObjective.EarliestArrival)]
    [InlineData((int)GraphJourneyObjective.Fastest)]
    public async Task DefaultTerminalsRemainUnobserved(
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
    public async Task CompleteObservedTerminalsExposeActualOwnerProgram(
        int objectiveValue
    )
    {
        // Arrange
        var objective = (GraphJourneyObjective)objectiveValue;
        var available = new AvailabilityRecorder(
            new GraphRecurrenceAvailabilitySource(
                GraphDurationContributionTests.Rule(0, 10, 20, 1)));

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
    public async Task ProvedNegativeCountsOnlyActualEof()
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
    public async Task ActualRecurringDurationAndCutsShareTheFusedCredit()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 10, 20, 1);
        var cutProbe = new ContributionCutProbe([new GraphJourneyTemporalRange(0, 2)]);
        var cuts = new AvailabilityRecorder(cutProbe);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(10)),
                TimeSpan.FromTicks(1),
                Utc(0),
                1,
                2));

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
            final.Work(GraphObservationMetric.AvailabilitySourceOpens)
            > availability.OpenCalls
            + target.OpenCalls);

        Assert.Equal(
            final.Work(GraphObservationMetric.ProjectionRowsCommitted),
            final.Work(GraphObservationMetric.ProjectionRowsCopied));
    }

    /// <summary>DJO-05: detached range work retains its own ticket, lazy queue and real target-tail owners.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetachedWideFamilyOwnsTicketAndLazyHelper(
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

    /// <summary>DJO-06: an equal valid full pair finishes without opening a dedicated tail for measurement.</summary>
    [Fact]
    public async Task EqualFullPairDoesNotOpenSpeculativeTailForMeasurement()
    {
        // Arrange
        var target = new AvailabilityRecorder(
            new JourneyLiteralAvailability(
                [new GraphJourneyTemporalRange(0, (BigInteger)DateTime.MaxValue.Ticks + 11)]));

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var diagnostics = Observed();
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest);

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
        Assert.Equal(0, target.LiveCursors);
        Assert.NotNull(result.Journey);
        Assert.Equal(
            11,
            Assert.Single(result.Journey)
                .Edge.Key);

        Assert.True(result.IsOptimal);
        Assert.Equal(1, result.Journey.Duration.Ticks);
        Assert.Equal(1, target.OpenCalls);
        Assert.Equal(0, target.DedicatedTailOpens);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TailProofOwner)
                .Acquired);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TailWindowRow)
                .Acquired);

        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
    }

    /// <summary>DJO-07: real inverse arithmetic exposes encoding width while a true finite end excludes K.</summary>
    [Fact]
    public async Task ActualWideInverseReportsExistingIntermediateWidths()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(maximum, k),
                new GraphDurationFunction(long.MaxValue - 1, long.MaxValue, long.MaxValue - 1),
                maximum),
        ]);

        var target = new AvailabilityRecorder(new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, k)]));
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration)]);

        var request = new GraphJourneyRequest(
            Utc(maximum),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = Observed();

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
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
        Assert.True(final.Work(GraphObservationMetric.IntervalInversions) > 0);
        Assert.True(
            final.Magnitude(GraphObservationNumeric.InverseIntermediate)
                .Observations
            > 0);

        // WHY: q-p*M and the actual q*bound constraints need16 signed encoding bytes, not16 heap bytes.
        Assert.Equal(
            16,
            final.Magnitude(GraphObservationNumeric.InverseIntermediate)
                .MaximumSignedBytes);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);
    }

    /// <summary>
    /// DJO-08: observed exact and exploratory calls preserve independent source and cleanup failures.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceAndCleanupObjectsRemainErrorsWithObservations(
        bool exploratory
    )
    {
        // Arrange
        var read = new InvalidOperationException("literal source read failure");
        var cleanup = new IOException("independent source cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))])
        {
            JourneyReadFailure = read,
            JourneyDisposeFailure = cleanup,
        };

        var diagnostics = Observed();
        var traversal = Traversal(source, diagnostics);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "S",
                    "T",
                    Exact(),
                    options: Measured(),
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "S",
                    "T",
                    Exact(),
                    options: Measured(),
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var final = AssertClosed(source, diagnostics);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Collection(failures, failure => Assert.Same(read, failure), failure => Assert.Same(cleanup, failure));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceOpens));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceReads));
        Assert.Equal(0, final.Work(GraphObservationMetric.EdgeSourceEofs));
        Assert.Equal(1, final.Work(GraphObservationMetric.CursorCleanups));
        Assert.Equal(1, source.JourneyDisposeCalls);
    }

    /// <summary>DJO-09: an actual current examination limit gives an incomplete proof with no partial output.</summary>
    [Fact]
    public async Task CurrentWorkBudgetStopIsTruthfullyIncomplete()
    {
        // Arrange
        var source = TwoHop();
        var diagnostics = Observed();

        // Act
        var result = await Traversal(source, diagnostics)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: Measured(0),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.Null(result.Incumbent);
        Assert.Equal(0, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
    }

    /// <summary>DJO-10: a current-owned acquisition failure during real cursor cleanup remains an error.</summary>
    [Fact]
    public async Task OwnedCleanupBudgetCannotBecomeExploratorySuccess()
    {
        // Arrange
        var clock = new ControlledClock();
        var target = new CleanupBudgetAvailability(clock);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var diagnostics = Observed();
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 256,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await Traversal(source, diagnostics, clock)
                .ExploreAsync(
                    "S",
                    "T",
                    Exact(),
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        AssertClosed(source, diagnostics);
        Assert.Equal(0, target.LiveCursors);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Same(target.Failure, budget);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(budget));
        Assert.True(budget.HasCleanupOrigin);
        Assert.False(source.LastExecution.IsEligibleBudgetStop(budget));
        Assert.Equal(1, target.DisposeCalls);
    }

    /// <summary>DJO-11: cancellation reaches the original scope inside its first real cached target-row scan.</summary>
    [Fact]
    public async Task RemainingNativeMinimumChecksCancellationInsideItsRowScan()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var target = ScanTarget();
        var source = ScanSource(target);
        var diagnostics = Observed();
        var clock = new ScanClock(diagnostics.Observations!, target, cancellation);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1,
            MaxRetainedSearchStates = 4096,
            MaxElapsedTime = TimeSpan.FromDays(1),
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source, diagnostics, clock)
            .ExecuteAsync(
                "S",
                "T",
                ScanRequest(),
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: cancellation.Token));

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(
            cancellation.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(error)
                .CancellationToken);

        AssertScanStoppedInsideFirstBatch(source, target, clock, final);
        Assert.Equal(0, clock.LastTimestamp);
    }

    /// <summary>DJO-12: a fixed deterministic clock enforces elapsed budget within the same metadata scan.</summary>
    [Fact]
    public async Task RemainingNativeMinimumChecksElapsedBudgetInsideItsRowScan()
    {
        // Arrange
        var target = ScanTarget();
        var source = ScanSource(target);
        var diagnostics = Observed();
        var clock = new ScanClock(diagnostics.Observations!, target, null);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1,
            MaxRetainedSearchStates = 4096,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source, diagnostics, clock)
            .ExecuteAsync(
                "S",
                "T",
                ScanRequest(),
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, target.LiveCursors);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        AssertScanStoppedInsideFirstBatch(source, target, clock, final);
        Assert.Equal(10, clock.LastTimestamp);
    }

    /// <summary>DJO-13: a real component history exposes a noncurrent ancestor without another payload owner.</summary>
    [Fact]
    public void PublishedSubsetFindsRealNoncurrentPredecessorWithoutDuplicatingPayload()
    {
        // Arrange
        var diagnostics = Observed();
        var execution = new GraphExecutionScope(
            Measured(),
            observations: diagnostics.Observations,
            timeProvider: default,
            cancellationToken: TestContext.Current.CancellationToken);

        var comparer = new CountingComparer();
        var state = new GraphJourneyStateStore<string, int>(
            execution,
            comparer,
            Exact(),
            GraphJourneyReduction.None,
            false,
            diagnostics);

        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("A"), new JourneyOracleNode("X"), new JourneyOracleNode("B"),
                new JourneyOracleNode("D"),
            ],
            [
                LiteralEdge(10, "A", "X", 0, 0), LiteralEdge(11, "X", "B", 0, 1),
                LiteralEdge(12, "B", "D", 1, 2), LiteralEdge(13, "A", "B", 0, 1),
            ]);

        // Act
        var initial = state.Initial(Node("A"));
        var x = AddLiteral(state, initial, "X", 10, 0, 0);
        var old = AddLiteral(state, x, "B", 11, 0, 1);
        var child = AddLiteral(state, old, "D", 12, 1, 2);
        GraphReadCleanup.Throw(state.CaptureRelease(x, null));
        GraphReadCleanup.Throw(state.CaptureRelease(old, null));
        var replacement = AddLiteral(state, initial, "B", 13, 0, 1);
        var before = diagnostics.Observations!.Capture();
        var comparerBefore = comparer.Calls;
        state.ObserveOwnership(GraphJourneyOwnershipBoundary.Published);
        var comparerAfter = comparer.Calls;
        var subset = diagnostics.LastOwnership;
        var observed = diagnostics.Observations.Capture();
        var journey = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        var original = state.Borrow(state.Parent(child))
            .Edge;

        var cleanup = state.CaptureRelease(replacement, null);
        cleanup = state.CaptureRelease(child, cleanup);
        cleanup = state.CaptureRelease(initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        // WHY: The caller now owns the completed output; only its real query reservation transfers.
        cleanup = GraphReadCleanup.Release(execution, journey.Count, cleanup, GraphRetainedRole.TimedOutputStep);
        var final = diagnostics.Observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Null(cleanup);
        Assert.Equal(comparerBefore, comparerAfter);
        Assert.Equal(GraphJourneyOwnershipBoundary.Published, subset.Boundary);
        Assert.Equal(5, subset.LivePayloads);
        Assert.Equal(3, subset.CurrentPayloads);
        Assert.Equal(1, subset.InitialPayloads);
        Assert.Equal(1, subset.NoncurrentPayloads);
        Assert.Equal(0, subset.PendingPayloads);
        Assert.Equal(3, subset.MaximumParentDepth);
        Assert.Equal(
            before.Role(GraphRetainedRole.LabelPayload)
                .Acquired,
            observed.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        Assert.Equal(before.ObservedRetained, observed.ObservedRetained);
        Assert.Equal(1, diagnostics.MaximumNoncurrentOwnership.NoncurrentPayloads);
        Assert.Equal(11, original);
        Assert.Equal(11, journey[1].Edge.Key);
        GraphJourneyWitnessOracle.AssertValid(graph, "A", "D", Exact(), journey);
        Write("DJO-13 component", final, execution);
    }

    /// <summary>DJO-14: a real64-edge query reaches output reservation before its logical capacity denial.</summary>
    [Fact]
    public async Task WholeQueryOutputDenialLeavesNoUnpublishedSteps()
    {
        // Arrange
        var source = Chain(64);
        var diagnostics = Observed();

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(
                source,
                diagnostics,
                reductions: GraphJourneyReduction.None)
            .ExecuteAsync(
                "N0",
                "N64",
                Exact(),
                options: Measured(retained: 160),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var final = AssertClosed(source, diagnostics);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        Assert.Equal(64, source.LastExecution.ExaminedTransitions);
        Assert.Equal(64, final.Work(GraphObservationMetric.ReconstructionLinksScanned));
        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(64, diagnostics.LastOwnership.MaximumParentDepth);
    }

    /// <summary>DJO-15: elapsed failure after one true output store clears all64 allocated output slots.</summary>
    [Fact]
    public async Task WholeQueryPartialOutputClearsTheRealArrayAfterOneStore()
    {
        // Arrange
        var source = Chain(64);
        var diagnostics = Observed();
        var fillCheckpoints = 0;
        var expired = false;
        long reservedAtExpiry = 0;
        var clock = new ControlledClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                var reserved = diagnostics.Observations!
                    .Capture()
                    .Role(GraphRetainedRole.TimedOutputStep)
                    .Current;

                if (reserved == 64
                    && ++fillCheckpoints == 2)
                {
                    reservedAtExpiry = reserved;
                    expired = true;

                    return 10;
                }

                return 0;
            },
        };

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1000,
            MaxRetainedSearchStates = 1024,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(
                source,
                diagnostics,
                clock,
                GraphJourneyReduction.None)
            .ExecuteAsync(
                "N0",
                "N64",
                Exact(),
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var final = AssertClosed(source, diagnostics);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(budget));
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.False(budget.HasCleanupOrigin);
        Assert.True(expired);
        Assert.Equal(2, fillCheckpoints);
        Assert.Equal(64, reservedAtExpiry);
        Assert.Equal(64, final.Work(GraphObservationMetric.ReconstructionLinksScanned));
        Assert.Equal(1, final.Work(GraphObservationMetric.OutputStepsConstructed));
        Assert.Equal(64, final.Work(GraphObservationMetric.OutputStepsCleared));
        Assert.Equal(
            64,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(
            64,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Released);

        Assert.Equal(64, diagnostics.LastOwnership.MaximumParentDepth);
    }

    /// <summary>DJO-16: an actual elapsed stop transfers only its already completed independent incumbent.</summary>
    [Fact]
    public async Task CompleteIncumbentTransfersAfterOptionalStop()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var diagnostics = Observed();
        long previous = 0;
        var expired = false;
        var clock = new ControlledClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                if (diagnostics.Admitted == 0
                    || source.LastExecution?.RetainedRecords is not { } retained)
                {
                    return 0;
                }

                // WHY: This is the proven publication/output-before-first-retirement schedule;
                // no owner count or elapsed stop is manufactured by the observation collector.
                expired = retained < previous;
                previous = retained;

                return expired
                    ? 10
                    : 0;
            },
        };

        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 256,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var result = await Traversal(source, diagnostics, clock, GraphJourneyReduction.None)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.True(expired);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.NotNull(result.Incumbent);
        Assert.Equal(
            11,
            Assert.Single(result.Incumbent)
                .Edge.Key);

        Assert.Equal(0, result.Incumbent.Duration.Ticks);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(1, final.Work(GraphObservationMetric.OutputStepsConstructed));
        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsCleared));
    }

    /// <summary>DJO-17: complete point proof needs two real batches and its natural130-record peak.</summary>
    [Fact]
    public async Task ZeroEdgePointProofWaitsForItsActualTwoBatches()
    {
        // Arrange
        var rows = new GraphJourneyTemporalRange[129];

        for (var index = 0; index < rows.Length; index++)
        {
            rows[index] = new GraphJourneyTemporalRange(0, 1);
        }

        var available = new AvailabilityRecorder(new JourneyLiteralAvailability(rows));
        var source = new GraphJourneyReadSourceFixture<string>([Node("S", available)], []);
        var diagnostics = Observed();

        // Act
        var result = await Traversal(source, diagnostics)
            .ExecuteAsync(
                "S",
                "S",
                Exact(),
                options: Measured(0, 130),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.Equal(0, available.LiveCursors);
        Assert.Equal(2, available.ReadCalls);
        Assert.Equal(129, available.RowsReturned);
        Assert.True(available.LastCoverage.IsComplete);
        Assert.NotNull(result.Journey);
        Assert.Empty(result.Journey);
        Assert.Equal(0, result.Journey.Duration.Ticks);
        Assert.Equal(0, result.Journey.ArrivalUtc.Ticks);
        Assert.Null(result.Journey.FirstDepartureUtc);
        Assert.Equal(0, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(130, final.ObservedPeak);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.SourceCursor)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionBatch)
                .AtGlobalPeak);

        Assert.Equal(
            128,
            final.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(2, final.Work(GraphObservationMetric.AvailabilitySourceReads));
        Assert.Equal(0, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
    }

    /// <summary>DJO-18: a real earlier scope's budget failure cannot become the current exploration stop.</summary>
    [Fact]
    public async Task ForeignRealBudgetFailureIsStillASourceError()
    {
        // Arrange
        var earlier = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            TestContext.Current.CancellationToken);

        var marker = DeniedForeignAcquisition(earlier);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]) { JourneyReadFailure = marker };

        var diagnostics = Observed();

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source, diagnostics)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        AssertClosed(source, diagnostics);
        Assert.Equal(0, earlier.RetainedRecords);
        Assert.Same(marker, error);
        Assert.True(earlier.IsOwnedBudgetFailure(marker));
        Assert.False(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        Assert.False(marker.HasCleanupOrigin);
    }

    private static GraphJourneyDiagnostics Observed() => new() { Observations = new GraphExecutionObservations() };

    private static GraphQueryOptions Measured(
        long transitions = 1000,
        long retained = 4096
    )
        => new()
        {
            MaxExaminedTransitions = transitions,
            MaxRetainedSearchStates = retained,
        };

    private static GraphJourneyRequest Exact(
        GraphJourneyObjective objective = GraphJourneyObjective.EarliestArrival
    )
        => new(Utc(0), GraphJourneyStartMode.Exact, GraphJourneyWaitMode.Forbidden, objective);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyDiagnostics diagnostics,
        TimeProvider? clock = null,
        GraphJourneyReduction reductions = GraphJourneyReduction.All
    ) => new(source, timeProvider: clock, reductions: reductions, diagnostics: diagnostics);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static GraphJourneyReadSourceFixture<string> TwoHop(
        IGraphJourneyAvailabilitySource? middle = null
    )
        => new(
            [Node("S"), Node("V", middle), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "V", "T", TimeSpan.FromTicks(1)),
            ]);

    private static JourneyOracleGraph TwoHopLiteral()
        => new(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("V", [new JourneyOracleWindow(0, 10)]),
                new JourneyOracleNode("T"),
            ],
            [LiteralEdge(11, "S", "V", 0, 1), LiteralEdge(12, "V", "T", 1, 2)]);

    private static JourneyOracleEdge LiteralEdge(
        int key,
        string from,
        string to,
        long departure,
        long arrival
    )
        => new(
            key,
            from,
            to,
            [new JourneyOracleWindow(departure, departure + 1)],
            [new JourneyOracleSection(new JourneyOracleWindow(departure, departure + 1), arrival - departure, 0, 1)]);

    private static void AssertTwoHopResult(
        GraphJourneyResult<string, string, int> result,
        GraphJourneyObjective objective
    )
    {
        Assert.Equal(objective, result.Objective);
        Assert.True(result.Exists);
        Assert.Equal(
            objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            result.IsOptimal);

        if (objective is GraphJourneyObjective.Existence)
        {
            Assert.Null(result.Journey);

            return;
        }

        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        Assert.Equal(2, journey.Count);
        Assert.Equal("S", journey.Start.Key);
        Assert.Equal("T", journey.End.Key);
        Assert.Equal(0, journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(2, journey.ArrivalUtc.Ticks);
        Assert.Equal(2, journey.Duration.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
        Assert.Equal(0, journey.TotalWaiting.Ticks);
        Assert.Equal(11, journey[0].Edge.Key);
        Assert.Equal(12, journey[1].Edge.Key);
        Assert.Equal(0, journey[0].DepartureUtc.Ticks);
        Assert.Equal(1, journey[0].ArrivalUtc.Ticks);
        Assert.Equal(1, journey[1].DepartureUtc.Ticks);
        Assert.Equal(2, journey[1].ArrivalUtc.Ticks);
    }

    private GraphExecutionObservations.Snapshot AssertClosed(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyDiagnostics diagnostics
    )
    {
        var final = Assert.IsType<GraphExecutionObservations.Snapshot>(diagnostics.Snapshot);
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        Write("whole query", final, execution);
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(execution.PeakRetainedRecords, final.ObservedPeak);

        return final;
    }

    private void Write(
        string point,
        GraphExecutionObservations.Snapshot final,
        GraphExecutionScope execution
    )
        => _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    point,
                    final.IsValid,
                    final.Invalidity,
                    final.ObservedRetained,
                    final.ObservedPeak,
                    final.Acquired,
                    final.Released,
                    final.RecordingOperations,
                    final.CapturedSnapshots,
                    final.PeakRoleCellsCopied,
                    final.SnapshotEntriesCopied,
                    execution.ExaminedTransitions,
                    note =
                        "Logical global peak uses simultaneous roles; capacities are slots "
                        + "and numeric widths are encoding. "
                        + "Clock snapshot reads are test observation work; "
                        + "no CPU or physical-byte threshold is asserted.",
                }));

    private static GraphJourneyReadSourceFixture<string> Chain(
        int edges
    )
    {
        var nodes = new GraphJourneyNodeFacts<string>[edges + 1];
        var originals = new JourneyTestEdge<string>[edges];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = Node("N" + index.ToString(CultureInfo.InvariantCulture));
        }

        for (var index = 0; index < originals.Length; index++)
        {
            originals[index] = new JourneyTestEdge<string>(
                1000 + index,
                nodes[index].Inspection.CanonicalKey,
                nodes[index + 1].Inspection.CanonicalKey,
                TimeSpan.FromTicks(1));
        }

        return new GraphJourneyReadSourceFixture<string>(nodes, originals);
    }

    private static AvailabilityRecorder ScanTarget()
    {
        var windows = new GraphJourneyTemporalRange[512];

        for (var index = 0; index < windows.Length; index++)
        {
            windows[index] = new GraphJourneyTemporalRange(4 * index + 1, 4 * index + 2);
        }

        return new AvailabilityRecorder(new JourneyLiteralAvailability(windows));
    }

    private static GraphJourneyReadSourceFixture<string> ScanSource(
        AvailabilityRecorder target
    )
        => new([Node("S"), Node("T", target)], [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

    private static GraphJourneyRequest ScanRequest()
        => new(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            latestFirstDeparture: Utc(2047),
            latestArrival: Utc(2048));

    private static void AssertScanStoppedInsideFirstBatch(
        GraphJourneyReadSourceFixture<string> source,
        AvailabilityRecorder target,
        ScanClock clock,
        GraphExecutionObservations.Snapshot final
    )
    {
        Assert.True(clock.Armed);
        Assert.True(clock.Triggered);
        Assert.Equal(16, clock.InspectionsAtTrigger);
        Assert.Equal(1, target.ReadCalls);
        Assert.Equal(128, target.RowsReturned);
        Assert.False(target.LastCoverage.IsComplete);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.InRange(final.Work(GraphObservationMetric.AvailabilityWindowsScanned) - clock.BaselineScans, 16, 127);
        Assert.Equal(128, final.Work(GraphObservationMetric.AvailabilityRowsCopied));
        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
    }

    /// <summary>Derives each component label from its real predecessor and the declared literal edge.</summary>
    private static int AddLiteral(
        GraphJourneyStateStore<string, int> state,
        int parent,
        string node,
        int edgeKey,
        long departure,
        long arrival
    )
    {
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                node,
                edgeKey,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node(node),
            TimeSpan.FromTicks(arrival - departure));

        long first;
        long waiting;
        long hops;

        {
            ref readonly var prefix = ref state.Borrow(parent);
            first = prefix.IsInitial
                ? departure
                : prefix.FirstDeparture;

            waiting = prefix.IsInitial
                ? 0
                : prefix.TotalWait + departure - prefix.Arrival;

            hops = prefix.Hops + 1;
        }

        var result = state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);

        if (result < 0)
        {
            throw new InvalidOperationException("The declared genuine component history was rejected.");
        }

        return result;
    }

    private static GraphBudgetExceededException DeniedForeignAcquisition(
        GraphExecutionScope earlier
    )
    {
        try
        {
            earlier.Retain(1, GraphRetainedRole.SourceCursor);
        }
        catch (GraphBudgetExceededException failure)
        {
            return failure;
        }

        throw new InvalidOperationException("A zero-capacity foreign scope accepted an actual cursor reservation.");
    }

    /// <summary>Counts comparer use so a synchronous subset observation cannot hide semantic lookups.</summary>
    private sealed class CountingComparer : IEqualityComparer<string>
    {
        internal int Calls { get; private set; }

        /// <inheritdoc />
        public bool Equals(
            string? x,
            string? y
        )
        {
            Calls++;

            return StringComparer.Ordinal.Equals(x, y);
        }

        /// <inheritdoc />
        public int GetHashCode(
            string value
        )
        {
            Calls++;

            return StringComparer.Ordinal.GetHashCode(value);
        }
    }

    /// <summary>Delegates real source batches and coverage while recording only actual call values.</summary>
    private sealed class AvailabilityRecorder : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityRecorder(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int OpenCalls { get; private set; }
        internal int ReadCalls { get; private set; }
        internal int RowsReturned { get; private set; }
        internal int LiveCursors { get; private set; }
        internal int DedicatedTailOpens { get; private set; }
        internal GraphJourneyTemporalCoverage LastCoverage { get; private set; }

        /// <inheritdoc />
        public bool IsUnbounded => _inner.IsUnbounded;

        /// <inheritdoc />
        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            OpenCalls++;

            if (demand == new GraphTickRange(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive))
            {
                DedicatedTailOpens++;
            }

            var cursor = await _inner.OpenAsync(demand, execution, cancellationToken);
            LiveCursors++;

            return new Cursor(this, cursor);
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _inner;
            private readonly AvailabilityRecorder _owner;

            private bool _disposed;

            public Cursor(
                AvailabilityRecorder owner,
                IGraphJourneyAvailabilityCursor inner
            )
            {
                _owner = owner;
                _inner = inner;
            }

            /// <inheritdoc />
            public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

            /// <inheritdoc />
            public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _owner.ReadCalls++;
                var batch = await _inner.ReadAsync(maximumWindows, cancellationToken);
                _owner.RowsReturned += batch?.Count ?? 0;
                _owner.LastCoverage = _inner.Coverage;

                return batch;
            }

            /// <inheritdoc />
            public async ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                try
                {
                    await _inner.DisposeAsync();
                }
                finally
                {
                    _owner.LiveCursors--;
                }
            }
        }
    }

    /// <summary>Uses declared timestamps and test-local observation without a wall-clock timing condition.</summary>
    private sealed class ControlledClock : TimeProvider
    {
        internal long Ticks { get; set; }
        internal Func<long>? Observe { get; init; }

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp() => Observe?.Invoke() ?? Ticks;
    }

    /// <summary>Stops only after actual copied target rows enter the cooperative metadata scan.</summary>
    private sealed class ScanClock : TimeProvider
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly GraphExecutionObservations _observations;
        private readonly AvailabilityRecorder _target;

        public ScanClock(
            GraphExecutionObservations observations,
            AvailabilityRecorder target,
            CancellationTokenSource? cancellation
        )
        {
            _observations = observations;
            _target = target;
            _cancellation = cancellation;
        }

        internal bool Armed { get; private set; }
        internal bool Triggered { get; private set; }
        internal long BaselineScans { get; private set; }
        internal long InspectionsAtTrigger { get; private set; }
        internal long LastTimestamp { get; private set; }

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp()
        {
            if (!Triggered)
            {
                // WHY: These owned copies are test-clock overhead. The production loop has no callback,
                // and the separate copy metric prevents128 materializations from masquerading as scans.
                var snapshot = _observations.Capture();
                var inspected = snapshot.Work(GraphObservationMetric.AvailabilityWindowsScanned);

                if (!Armed
                    && _target.RowsReturned == 128
                    && snapshot.Work(GraphObservationMetric.AvailabilityRowsCopied) == 128)
                {
                    Armed = true;
                    BaselineScans = inspected;
                }

                if (Armed && inspected - BaselineScans >= 16)
                {
                    Triggered = true;
                    InspectionsAtTrigger = inspected - BaselineScans;
                    _cancellation?.Cancel();
                }
            }

            LastTimestamp = Triggered && _cancellation is null
                ? 10
                : 0;

            return LastTimestamp;
        }
    }

    /// <summary>Raises a genuine current-scope acquisition error inside actual source cursor cleanup.</summary>
    private sealed class CleanupBudgetAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly ControlledClock _clock;

        public CleanupBudgetAvailability(
            ControlledClock clock
        )
        {
            _clock = clock;
        }

        internal int LiveCursors { get; private set; }
        internal int DisposeCalls { get; private set; }
        internal GraphBudgetExceededException? Failure { get; private set; }

        /// <inheritdoc />
        public bool IsUnbounded => false;

        /// <inheritdoc />
        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            LiveCursors++;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, _clock, demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly ControlledClock _clock;
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly CleanupBudgetAvailability _owner;

            private bool _disposed;

            public Cursor(
                CleanupBudgetAvailability owner,
                ControlledClock clock,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _clock = clock;
                _demand = demand;
                _execution = execution;
            }

            /// <inheritdoc />
            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true, true);

            /// <inheritdoc />
            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            /// <inheritdoc />
            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.DisposeCalls++;
                _owner.LiveCursors--;
                _clock.Ticks = 10;

                try
                {
                    // WHY: A real denied acquisition supplies this scope's identity. No exception is
                    // forged, no budget is padded, and a denied reservation owns no compensating record.
                    _execution.Retain(1, GraphRetainedRole.SourceCursor);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.Failure = failure;

                    throw;
                }

                _execution.Release(1, GraphRetainedRole.SourceCursor);

                return ValueTask.CompletedTask;
            }
        }
    }
}
