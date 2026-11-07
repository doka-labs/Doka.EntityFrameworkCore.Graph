using System.Text.Json;

namespace Doka.Graph.Tests;

public sealed class GraphJourneyFootprintTests
{
    private readonly ITestOutputHelper _output;

    public GraphJourneyFootprintTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    [Fact]
    public async Task LargerFiniteDagCompletesTheLiteralLayeredOptimum()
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
    public async Task ForcedDiamondHistoryRetainsNoncurrentParentsAndOriginalWitness()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.DiamondHistory();
        using var reduced = GraphJourneyFootprintFixtures.DiamondHistory();
        using var unobserved = GraphJourneyFootprintFixtures.DiamondHistory();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];
        var runs = new GraphJourneyFootprintFixtures.OwnerRun[3];
        var io = new GraphJourneyFootprintFixtures.RecorderReport[3];

        // Act
        for (var index = 0; index < runs.Length; index++)
        {
            runs[index] = await GraphJourneyFootprintFixtures.RunDiamondAsync(
                scenes[index],
                (GraphJourneyFootprintFixtures.Mode)index,
                TestContext.Current.CancellationToken);

            io[index] = scenes[index]
                .Recorder
                .Capture();
        }

        // Assert
        for (var index = 0; index < runs.Length; index++)
        {
            var run = runs[index];
            Write(
                _output,
                new Report(
                    "FP02",
                    run.Mode.ToString(),
                    "owner-lifetime-valid-nonoptimal",
                    scenes[index].Input,
                    run.Diagnostics,
                    io[index],
                    run.FinalRetained,
                    null,
                    run.Final?.ObservedPeak,
                    new
                    {
                        witness = WitnessData(run.Journey),
                        optimalityClaim = false,
                        fullTerminalOrSourceIoScope = false,
                    },
                    new Stages(run.BeforeOutput, run.WithOutput, null)));

            GraphJourneyFootprintFixtures.AssertDiamond(scenes[index], run);
            Assert.True(io[index].IsValid);
            Assert.Equal(0, io[index].DroppedCalls);
            Assert.Empty(
                io[index]
                    .Calls
                    .ToArray());

            foreach (var source in io[index].Sources)
            {
                Assert.Equal(0, source.Opens);
                Assert.Equal(0, source.LiveCursors);
            }

            Assert.Equal(runs[0].Journey.ArrivalUtc, run.Journey.ArrivalUtc);
            Assert.Equal(runs[0].Journey.Count, run.Journey.Count);
        }
    }

    [Fact]
    public async Task NoWaitAntichainRecordsUnhelpfulDominanceOverhead()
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
    public async Task UtcRecurringProducerReportsCutsAndOriginalAffinePhase()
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
    public async Task CalendarGapAndFoldPartnerProducersRetainLiteralSchedule()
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

    [Fact]
    public async Task WideRawMetadataAndTailProofsKeepExactRangeOutcomes()
    {
        // Arrange
        var scenes = new GraphJourneyFootprintFixtures.Scene[9];

        for (var variant = 0; variant < 3; variant++)
        {
            for (var mode = 0; mode < 3; mode++)
            {
                scenes[variant * 3 + mode] = GraphJourneyFootprintFixtures.WideOrTail(variant);
            }
        }

        var runs = new GraphJourneyFootprintFixtures.TerminalRun[9];

        // Act
        for (var index = 0; index < scenes.Length; index++)
        {
            runs[index] = await GraphJourneyFootprintFixtures.RunAsync(
                scenes[index],
                (GraphJourneyFootprintFixtures.Mode)(index % 3),
                TestContext.Current.CancellationToken);
        }

        // Assert
        for (var variant = 0; variant < 3; variant++)
        {
            for (var mode = 0; mode < 3; mode++)
            {
                var index = variant * 3 + mode;
                WriteTerminal("FP06-" + variant.ToString(CultureInfo.InvariantCulture), scenes[index], runs[index]);
                GraphJourneyFootprintFixtures.AssertTerminal(scenes[index], runs[index]);
                AssertEquivalent(runs[variant * 3], runs[index]);

                if (variant > 0
                    && mode < 2)
                {
                    var ownership = runs[index].Diagnostics.LastOwnership;
                    Assert.Equal(GraphJourneyOwnershipBoundary.BeforeCleanup, ownership.Boundary);
                    Assert.Equal(0, ownership.LivePayloads);
                    Assert.Equal(0, ownership.PendingPayloads);
                    Assert.True(ownership.UsedSlots > 0);
                    var serialized = JsonSerializer.SerializeToElement(OwnershipData(ownership));
                    Assert.Equal(
                        "BeforeCleanup",
                        serialized
                            .GetProperty("boundary")
                            .GetString());

                    Assert.Equal(
                        ownership.FreeSlots,
                        serialized
                            .GetProperty("FreeSlots")
                            .GetInt32());

                    Assert.Equal(
                        ownership.UsedSlots,
                        serialized
                            .GetProperty("UsedSlots")
                            .GetInt32());
                }
            }
        }

        Assert.Equal(128, scenes[0].Input.RawDurationRows);
        Assert.Equal(1, scenes[0].Input.LiteralAvailabilityRows);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FailurePathsPreserveIdentityAndReleaseEveryRealOwner(
        int variant
    )
    {
        // Arrange
        var failure = (GraphJourneyFootprintFixtures.FailureCase)variant;
        using var reference = GraphJourneyFootprintFixtures.FailurePaths(
            failure,
            TestContext.Current.CancellationToken);

        using var reduced = GraphJourneyFootprintFixtures.FailurePaths(failure, TestContext.Current.CancellationToken);
        using var unobserved = GraphJourneyFootprintFixtures.FailurePaths(
            failure,
            TestContext.Current.CancellationToken);

        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];
        var runs = new GraphJourneyFootprintFixtures.TerminalRun[3];
        var gates = new GraphExecutionObservations.Snapshot?[3];
        var gateReached = new bool[3];

        // Act
        for (var index = 0; index < scenes.Length; index++)
        {
            var mode = (GraphJourneyFootprintFixtures.Mode)index;

            if (failure is GraphJourneyFootprintFixtures.FailureCase.Cancellation)
            {
                var captured = await RunCancellationAsync(scenes[index], mode, TestContext.Current.CancellationToken);
                runs[index] = captured.Run;
                gates[index] = captured.Gate;
                gateReached[index] = captured.Reached;
            }
            else
            {
                runs[index] = await GraphJourneyFootprintFixtures.RunAsync(
                    scenes[index],
                    mode,
                    TestContext.Current.CancellationToken);
            }
        }

        // Assert
        for (var index = 0; index < scenes.Length; index++)
        {
            WriteTerminal("FP07-" + failure, scenes[index], runs[index], gates[index]);
            GraphJourneyFootprintFixtures.AssertTerminal(scenes[index], runs[index]);
            AssertEquivalent(runs[0], runs[index]);

            if (failure is GraphJourneyFootprintFixtures.FailureCase.Cancellation)
            {
                Assert.True(gateReached[index]);

                if (index < 2)
                {
                    Assert.NotNull(gates[index]);
                    Assert.True(gates[index]!.IsValid);
                    Assert.Equal(
                        1,
                        gates[index]!.Role(GraphRetainedRole.CutRow)
                            .Current);
                }
                else
                {
                    Assert.Null(gates[index]);
                }
            }
        }
    }

    private static async Task<GraphJourneyFootprintFixtures.TerminalRun[]> RunModesAsync(
        GraphJourneyFootprintFixtures.Scene[] scenes,
        CancellationToken cancellationToken
    )
    {
        var runs = new GraphJourneyFootprintFixtures.TerminalRun[3];

        for (var index = 0; index < runs.Length; index++)
        {
            runs[index] = await GraphJourneyFootprintFixtures.RunAsync(
                scenes[index],
                (GraphJourneyFootprintFixtures.Mode)index,
                cancellationToken);
        }

        return runs;
    }

    private static async Task<(
        GraphJourneyFootprintFixtures.TerminalRun Run,
        GraphExecutionObservations.Snapshot? Gate,
        bool Reached
        )> RunCancellationAsync(
        GraphJourneyFootprintFixtures.Scene scene,
        GraphJourneyFootprintFixtures.Mode mode,
        CancellationToken cancellationToken
    )
    {
        var control = scene.Failure!;
        var pending = GraphJourneyFootprintFixtures.RunAsync(scene, mode, cancellationToken);
        GraphExecutionObservations.Snapshot? gate = null;
        var reached = false;

        try
        {
            var completed = await Task
                .WhenAny(control.ReadStarted, pending)
                .WaitAsync(cancellationToken);

            reached = ReferenceEquals(completed, control.ReadStarted);

            if (reached)
            {
                gate = scene.Source.Inner.LastExecution?.Observations?.Capture();
                control.CancelOperation();
            }

            return (await pending, gate, reached);
        }
        finally
        {
            // WHY: A failed gate expectation must still cancel/drain actual query work before any test assertion.
            control.CancelOperation();
            control.ReleaseRead();
            await pending;
        }
    }

    private void AssertTerminalsAndWrite(
        string family,
        GraphJourneyFootprintFixtures.Scene[] scenes,
        GraphJourneyFootprintFixtures.TerminalRun[] runs
    )
    {
        for (var index = 0; index < runs.Length; index++)
        {
            WriteTerminal(family, scenes[index], runs[index]);
            GraphJourneyFootprintFixtures.AssertTerminal(scenes[index], runs[index]);
            AssertEquivalent(runs[0], runs[index]);
        }
    }

    private void WriteTerminal(
        string family,
        GraphJourneyFootprintFixtures.Scene scene,
        GraphJourneyFootprintFixtures.TerminalRun run,
        GraphExecutionObservations.Snapshot? gate = null
    )
        => Write(
            _output,
            new Report(
                family,
                run.Mode.ToString(),
                "actual-terminal",
                scene.Input,
                run.Diagnostics,
                run.Io,
                run.FinalRetained,
                run.Examined,
                scene.Source.Inner.LastExecution?.PeakRetainedRecords,
                new
                {
                    outcome = run.Result?.Outcome.ToString(),
                    optimal = run.Result?.IsOptimal,
                    witness = WitnessData(run.Result?.Journey),
                    complete = run.Exploration?.IsComplete,
                    stop = run.Exploration?.StopReason.ToString(),
                    incumbent = WitnessData(run.Exploration?.Incumbent),
                    failure = ErrorData(run.Error, scene.Failure),
                },
                new Stages(null, null, gate)));

    private static void AssertEquivalent(
        GraphJourneyFootprintFixtures.TerminalRun reference,
        GraphJourneyFootprintFixtures.TerminalRun other
    )
    {
        if (reference.Error is OperationCanceledException)
        {
            Assert.IsAssignableFrom<OperationCanceledException>(other.Error);
        }
        else
        {
            Assert.Equal(reference.Error?.GetType(), other.Error?.GetType());
        }

        Assert.Equal(reference.Result?.Outcome, other.Result?.Outcome);
        Assert.Equal(reference.Result?.Objective, other.Result?.Objective);

        if (reference.Result?.Objective is GraphJourneyObjective.Fastest)
        {
            Assert.Equal(reference.Result?.Journey?.Duration, other.Result?.Journey?.Duration);
        }
        else
        {
            Assert.Equal(reference.Result?.Journey?.ArrivalUtc, other.Result?.Journey?.ArrivalUtc);
        }

        Assert.Equal(reference.Result?.Journey?.Count, other.Result?.Journey?.Count);
        Assert.Equal(reference.Exploration?.StopReason, other.Exploration?.StopReason);
        Assert.Equal(reference.Exploration?.IsComplete, other.Exploration?.IsComplete);
    }

    /// <summary>Writes one complete execution record, projecting spans explicitly into report arrays.</summary>
    internal static void Write(
        ITestOutputHelper output,
        Report report
    )
    {
        var calls = new object[report.Io.Calls.Length];

        for (var index = 0; index < calls.Length; index++)
        {
            var call = report.Io.Calls[index];
            calls[index] = new
            {
                source = call.Source.Kind.ToString(),
                call.Source.Node,
                call.Source.Edge,
                call.Cursor,
                stage = call.Stage.ToString(),
                start = call.Demand?.StartInclusive,
                end = call.Demand?.EndExclusive,
                direction = call.Direction?.ToString(),
                call.RequestedMaximum,
                call.DelegatedMaximum,
                call.ReturnedRows,
                status = call.Status.ToString(),
            };
        }

        var sources = new object[report.Io.Sources.Length];

        for (var index = 0; index < sources.Length; index++)
        {
            var source = report.Io.Sources[index];
            sources[index] = new
            {
                kind = source.Kind.ToString(),
                source.Opens,
                source.Reads,
                source.Eofs,
                source.Rows,
                source.Cleanups,
                source.LiveCursors,
                source.OpenFailures,
                source.ReadFailures,
                source.CleanupFailures,
            };
        }

        var diagnostics = report.Diagnostics;
        var observed = diagnostics.Observations is not null;
        output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    schema = "journey-footprint-v1",
                    report.Case,
                    report.Mode,
                    report.Scope,
                    immutableInputPreparedBeforeExecution = report.ImmutableInput,
                    inputNote = "Declared lengths/preparation are separate from query-owned copies and preparation; "
                        + "their construction time and physical memory are not measured here.",
                    report.Outcome,
                    report.FinalRetained,
                    report.Examined,
                    budgetCounterPeak = report.BudgetPeak,
                    ledger = SnapshotData(diagnostics.Snapshot),
                    boundarySubsets = observed
                        ? new
                        {
                            last = OwnershipData(diagnostics.LastOwnership),
                            greatestSampledNoncurrent = diagnostics.MaximumNoncurrentOwnership.NoncurrentPayloads > 0
                                ? OwnershipData(diagnostics.MaximumNoncurrentOwnership)
                                : null,
                            note =
                                "Sampled subsets belong to payload ownership, not extra owners or exact global maxima. "
                                + "Null means no such sample; a default value is not an observed empty arena.",
                        }
                        : null,
                    stages = report.Stages is { } stages
                        ? new
                        {
                            beforeOutput = SnapshotData(stages.BeforeOutput),
                            withOutput = SnapshotData(stages.WithOutput),
                            cancellationGate = SnapshotData(stages.CancellationGate),
                            note =
                                "Gate/lifetime capture and scan overhead is included in the final collector counters.",
                        }
                        : null,
                    searchWork = new
                    {
                        diagnostics.Generated,
                        diagnostics.Admitted,
                        diagnostics.Discarded,
                        diagnostics.Expanded,
                        diagnostics.Dominated,
                        diagnostics.Plateaus,
                        diagnostics.SourceReads,
                        diagnostics.TemporalOpens,
                        diagnostics.Seeds,
                        diagnostics.TranslationUsed,
                        diagnostics.BoundaryQueuesCreated,
                    },
                    actualIo = new
                    {
                        sources,
                        calls,
                        report.Io.Demands,
                    },
                    testRecorderOverhead = new
                    {
                        logEntries = calls.Length,
                        report.Io.LogCapacitySlots,
                        GraphJourneyFootprintFixtures.Recorder.FixedCounterLongCells,
                        counterRawPayloadBytes = GraphJourneyFootprintFixtures.Recorder.FixedCounterLongCells * 8,
                        report.Io.CompletionUpdates,
                        report.Io.CaptureEntriesCopied,
                        report.Io.DroppedCalls,
                        report.Io.IsValid,
                        reportProjectionEntries = calls.Length + sources.Length,
                        note = "Log/wrapper/gate/report objects and summary scratch are test overhead; "
                            + "CLR headers, padding, physical sizes and serializer allocations are unmeasured.",
                    },
                    interpretation = observed
                        ? "Observed ownership/work; compare descriptively without a resource-winner "
                        + "or physical-byte claim."
                        : "Collector-null control retains scalar diagnostics and this test recorder. "
                        + "It does not prove zero normal-path branches, reference slots or allocation overhead.",
                    comparisonNote =
                        "IO recorder and library source counters are separate views, never summed as extra calls. "
                        + "Capacity is active backing slots; numeric widths are signed encoding bytes, not heap bytes.",
                }));
    }

    private static object? SnapshotData(
        GraphExecutionObservations.Snapshot? snapshot
    )
    {
        if (snapshot is null)
        {
            return null;
        }

        var roles = new object[snapshot.Roles.Length];

        for (var index = 0; index < roles.Length; index++)
        {
            var role = snapshot.Roles[index];
            roles[index] = new
            {
                name = role.Role.ToString(),
                role.Current,
                role.Peak,
                role.Acquired,
                role.Released,
                role.AtGlobalPeak,
            };
        }

        var capacities = new object[snapshot.Capacities.Length];

        for (var index = 0; index < capacities.Length; index++)
        {
            var capacity = snapshot.Capacities[index];
            capacities[index] = new
            {
                name = capacity.Storage.ToString(),
                capacity.Current,
                capacity.Peak,
                capacity.AddedSlots,
                capacity.WithdrawnSlots,
                capacity.Growths,
            };
        }

        var numeric = new object[snapshot.Magnitudes.Length];

        for (var index = 0; index < numeric.Length; index++)
        {
            var magnitude = snapshot.Magnitudes[index];
            numeric[index] = new
            {
                name = magnitude.Numeric.ToString(),
                magnitude.Observations,
                magnitude.MaximumSignedBytes,
            };
        }

        var work = new object[(int)GraphObservationMetric.Count];

        for (var index = 0; index < work.Length; index++)
        {
            var metric = (GraphObservationMetric)index;
            work[index] = new
            {
                name = metric.ToString(),
                count = snapshot.Work(metric),
            };
        }

        return new
        {
            snapshot.IsValid,
            invalidity = snapshot.Invalidity.ToString(),
            snapshot.ObservedRetained,
            snapshot.ObservedPeak,
            snapshot.Acquired,
            snapshot.Released,
            roles,
            globalPeakVector = "roles[].AtGlobalPeak is simultaneous; independent role.Peak values are not summed.",
            capacities,
            numeric,
            work,
            collectorOverhead = new
            {
                CollectorArrayCount = GraphExecutionObservations.FixedArrayCount,
                CollectorLongSlots = GraphExecutionObservations.FixedLongSlots,
                rawLongArrayPayloadBytes = GraphExecutionObservations.FixedLongSlots * 8,
                snapshot.RecordingOperations,
                snapshot.CapturedSnapshots,
                snapshot.PeakRoleCellsCopied,
                snapshot.SnapshotEntriesCopied,
                reportProjectionEntries = roles.Length + capacities.Length + numeric.Length + work.Length,
                note = "Recording payload and copy/scan work are not total CLR footprint or optimization savings.",
            },
        };
    }

    private static object? OwnershipData(
        GraphJourneyOwnershipSubset subset
    ) => subset == default
        ? null
        : new
        {
            boundary = subset.Boundary.ToString(),
            subset.LivePayloads,
            subset.CurrentPayloads,
            subset.InitialPayloads,
            subset.NoncurrentPayloads,
            subset.PendingPayloads,
            subset.FreeSlots,
            subset.UsedSlots,
            subset.LiveReferences,
            subset.MaximumParentDepth,
        };

    internal static object? WitnessData(
        GraphJourney<string, string, int>? journey
    )
    {
        if (journey is null)
        {
            return null;
        }

        var steps = new object[journey.Count];

        for (var index = 0; index < steps.Length; index++)
        {
            var step = journey[index];
            steps[index] = new
            {
                edge = step.Edge.Key,
                from = step.From.Key,
                to = step.To.Key,
                visitArrival = step.VisitArrivalUtc.Ticks,
                departure = step.DepartureUtc.Ticks,
                arrival = step.ArrivalUtc.Ticks,
                kind = step.Edge.Kind.ToString(),
                step.IsReversed,
            };
        }

        return new
        {
            start = journey.Start.Key,
            end = journey.End.Key,
            hops = journey.Count,
            firstDeparture = journey.FirstDepartureUtc?.Ticks,
            arrival = journey.ArrivalUtc.Ticks,
            duration = journey.Duration.Ticks,
            initialDelay = journey.InitialDelay.Ticks,
            totalWaiting = journey.TotalWaiting.Ticks,
            steps,
        };
    }

    private static object? ErrorData(
        Exception? error,
        GraphJourneyFootprintFixtures.FailureControl? control
    )
    {
        if (error is null)
        {
            return null;
        }

        var leaves = error is AggregateException aggregate
            ? aggregate.Flatten()
                .InnerExceptions
            : new List<Exception> { error }.AsReadOnly();

        var records = new object[leaves.Count];

        for (var index = 0; index < records.Length; index++)
        {
            var leaf = leaves[index];
            records[index] = new
            {
                type = leaf.GetType()
                    .Name,
                originalReadMarker = ReferenceEquals(leaf, control?.ReadMarker),
                originalCleanupMarker = ReferenceEquals(leaf, control?.CleanupMarker),
                journeyReason = (leaf as GraphJourneyException)?.JourneyReason.ToString(),
                budget = (leaf as GraphBudgetExceededException)?.Budget.ToString(),
                originalOperationToken = leaf is OperationCanceledException canceled && control is not null
                    ? canceled.CancellationToken == control.OperationToken
                    : (bool?)null,
            };
        }

        return new
        {
            type = error.GetType()
                .Name,
            leaves = records,
        };
    }

    /// <summary>Contains report inputs; errors are projected without serializing execution identity.</summary>
    internal sealed record Report(
        string Case,
        string Mode,
        string Scope,
        object ImmutableInput,
        GraphJourneyDiagnostics Diagnostics,
        GraphJourneyFootprintFixtures.RecorderReport Io,
        long? FinalRetained,
        long? Examined,
        long? BudgetPeak,
        object Outcome,
        Stages? Stages = null
    );

    /// <summary>Names optional actual lifetime samples, never another whole-operation peak.</summary>
    internal sealed record Stages(
        GraphExecutionObservations.Snapshot? BeforeOutput,
        GraphExecutionObservations.Snapshot? WithOutput,
        GraphExecutionObservations.Snapshot? CancellationGate
    );
}
