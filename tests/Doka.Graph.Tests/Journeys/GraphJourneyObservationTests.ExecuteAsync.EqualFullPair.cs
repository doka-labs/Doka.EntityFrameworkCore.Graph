namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>DJO-06: an equal valid full pair finishes without opening a dedicated tail for measurement.</summary>
    [Fact]
    public async Task ExecuteAsync_EqualFullPair_DoesNotOpenSpeculativeTailForMeasurement()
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
    public async Task ExecuteAsync_ActualWideInverse_ReportsExistingIntermediateWidths()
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

    /// <summary>DJO-11: cancellation reaches the original scope inside its first real cached target-row scan.</summary>
    [Fact]
    public async Task ExecuteAsync_RemainingNativeMinimum_ChecksCancellationInsideItsRowScan()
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
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        AssertScanStoppedInsideFirstBatch(source, target, clock, final);
        Assert.Equal(0, clock.LastTimestamp);
    }

    /// <summary>DJO-12: a fixed deterministic clock enforces elapsed budget within the same metadata scan.</summary>
    [Fact]
    public async Task ExecuteAsync_RemainingNativeMinimum_ChecksElapsedBudgetInsideItsRowScan()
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

    /// <summary>DJO-14: a real64-edge query reaches output reservation before its logical capacity denial.</summary>
    [Fact]
    public async Task ExecuteAsync_WholeQueryOutputDenial_LeavesNoUnpublishedSteps()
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
    public async Task ExecuteAsync_WholeQueryPartialOutput_ClearsTheRealArrayAfterOneStore()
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

    /// <summary>DJO-17: complete point proof needs two real batches and its natural130-record peak.</summary>
    [Fact]
    public async Task ExecuteAsync_ZeroEdgePointProof_WaitsForItsActualTwoBatches()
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
}
