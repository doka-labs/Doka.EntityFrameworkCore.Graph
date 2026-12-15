namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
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
            GraphJourneyFootprintFixtures.TerminalRun Run, GraphExecutionObservations.Snapshot? Gate, bool Reached )>
        RunCancellationAsync(
            GraphJourneyFootprintFixtures.Scene scene,
            GraphJourneyFootprintFixtures.Mode mode,
            CancellationToken cancellationToken
        )
    {
        var control = scene.Failure!;
        var pending = GraphJourneyFootprintFixtures.RunAsync(scene, mode, cancellationToken);
        GraphExecutionObservations.Snapshot? gate = null;

        try
        {
            var completed = await Task
                .WhenAny(control.ReadStarted, pending)
                .WaitAsync(cancellationToken);

            var reached = ReferenceEquals(completed, control.ReadStarted);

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
    ) => Write(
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
            Assert.IsType<OperationCanceledException>(other.Error, exactMatch: false);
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
        var calls = CallData(report);
        var sources = SourceData(report);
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

    private static object[] CallData(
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

        return calls;
    }

    private static object[] SourceData(
        Report report
    )
    {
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

        return sources;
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
}
