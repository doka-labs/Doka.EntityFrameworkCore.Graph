namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Creates the three distinct FP06 subscenes, never conflating finite K with infinity.</summary>
    internal static Scene WideOrTail(
        int variant
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(variant, 2);
        var recorder = new Recorder();
        var maximum = DateTime.MaxValue.Ticks;
        var end = maximum + 1;
        var key = 80000 + variant;
        var start = variant == 0
            ? 0
            : maximum;

        var target = CreateNode("T");
        IGraphDurationContributionSource? durations = null;

        if (variant == 0)
        {
            var origin = -(BigInteger.One << 100);
            var rows = new GraphDurationContribution[128];

            for (var index = 0; index < rows.Length; index++)
            {
                rows[index] = new GraphDurationContribution(
                    new GraphJourneyTemporalRange(0, 1),
                    new GraphDurationFunction((Int128)(origin + 1), 1, 1),
                    origin);
            }

            durations = Durations(recorder, key, new JourneyLiteralDurations(rows));
        }
        else
        {
            GraphJourneyTemporalRange[] windows = variant == 1
                ? [new GraphJourneyTemporalRange(0, end)]
                : [new GraphJourneyTemporalRange(0, end), new GraphJourneyTemporalRange(end, (BigInteger)end + 10)];

            target = GraphJourneyReadSourceFixture<string>.Node(
                "T",
                Availability(recorder, SourceKind.NodeAvailability, 0, new JourneyLiteralAvailability(windows), "T"));
        }

        return new Scene(
            variant switch
            {
                0 => Family.WideRaw,
                1 => Family.CertifiedNativeEnd,
                _ => Family.UnknownTail,
            },
            [CreateNode("S"), target],
            [
                new JourneyTestEdge<string>(
                    key,
                    "S",
                    "T",
                    variant == 0
                        ? null
                        : TimeSpan.FromTicks(1),
                    durations,
                    Availability(
                        recorder,
                        SourceKind.EdgeAvailability,
                        key,
                        new JourneyLiteralAvailability(
                        [
                            new GraphJourneyTemporalRange(
                                start,
                                variant == 0
                                    ? 1
                                    : end),
                        ]))),
            ],
            new GraphJourneyRequest(
                Utc(start),
                GraphJourneyStartMode.Exact,
                variant == 0
                    ? GraphJourneyWaitMode.Forbidden
                    : GraphJourneyWaitMode.Allowed,
                GraphJourneyObjective.EarliestArrival),
            new InputSizes(
                2,
                1,
                RawDurationRows: variant == 0
                    ? 128
                    : 0,
                LiteralAvailabilityRows: variant == 0
                    ? 1
                    : variant + 1),
            recorder);
    }

    internal static Scene FailurePaths(
        FailureCase variant,
        CancellationToken cancellationToken
    )
    {
        var control = new FailureControl(variant, cancellationToken);
        var recorder = new Recorder();

        if (variant is FailureCase.TransitionBudget)
        {
            return new Scene(
                Family.Failure,
                [CreateNode("S"), CreateNode("V"), CreateNode("T")],
                [
                    Constant(
                        recorder,
                        90010,
                        "S",
                        "V",
                        0,
                        4,
                        1),
                    Constant(
                        recorder,
                        90011,
                        "V",
                        "T",
                        0,
                        4,
                        1),
                ],
                new GraphJourneyRequest(
                    Utc(0),
                    GraphJourneyStartMode.Exact,
                    GraphJourneyWaitMode.Forbidden,
                    GraphJourneyObjective.EarliestArrival,
                    latestArrival: Utc(3)),
                new InputSizes(3, 2, LiteralAvailabilityRows: 2),
                recorder,
                control);
        }

        var rule = GraphDurationContributionTests.Rule(0, 8, 16, 1);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(4)), TimeSpan.FromTicks(2)),
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(4), Utc(8)), TimeSpan.FromTicks(1)));

        var cuts = new RecordingAvailability(
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(2, 3)]),
            recorder,
            new Address(SourceKind.Cuts, "", 90000),
            control);

        return new Scene(
            Family.Failure,
            [CreateNode("S"), CreateNode("T")],
            [
                new JourneyTestEdge<string>(
                    90000,
                    "S",
                    "T",
                    DurationSource: Durations(recorder, 90000, new GraphRecurringDurationSource(template, rule, cuts)),
                    Availability: Availability(
                        recorder,
                        SourceKind.EdgeAvailability,
                        90000,
                        new GraphRecurrenceAvailabilitySource(rule, cuts))),
            ],
            new GraphJourneyRequest(
                Utc(0),
                GraphJourneyStartMode.AtOrAfter,
                GraphJourneyWaitMode.Allowed,
                GraphJourneyObjective.EarliestArrival,
                latestFirstDeparture: Utc(7),
                latestArrival: Utc(10),
                edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout),
            new InputSizes(2, 1, PeriodicRules: 1, OccurrencesPerRule: 1, TemplateSections: 2, RawCuts: 2),
            recorder,
            control);
    }

    /// <summary>Captures actual terminal data; the caller drives cancellation through the explicit gate.</summary>
    internal static async Task<TerminalRun> RunAsync(
        Scene scene,
        Mode mode,
        CancellationToken cancellationToken
    )
    {
        var diagnostics = CreateDiagnostics(mode);
        var traversal = new GraphJourneyTraversal<string, string, int>(
            scene.Source,
            reductions: Reduction(mode),
            diagnostics: diagnostics);

        GraphJourneyResult<string, string, int>? result = null;
        GraphJourneyExploration<string, string, int>? exploration = null;
        Exception? error = null;
        var operationCancellationToken = scene.Failure?.OperationToken ?? cancellationToken;

        try
        {
            if (scene.Failure?.Case is FailureCase.TransitionBudget)
            {
                exploration = await traversal.ExploreAsync(
                    "S",
                    "T",
                    scene.Request,
                    options: scene.Options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: operationCancellationToken);
            }
            else
            {
                result = await traversal.ExecuteAsync(
                    "S",
                    "T",
                    scene.Request,
                    options: scene.Options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: operationCancellationToken);
            }
        }
        catch (Exception failure)
        {
            error = failure;
        }

        return new TerminalRun(
            mode,
            result,
            exploration,
            error,
            diagnostics,
            scene.Recorder.Capture(),
            scene.Source.Inner.LastExecution?.RetainedRecords,
            scene.Source.Inner.LastExecution?.ExaminedTransitions,
            scene.Source.Inner.LiveJourneyCursors,
            scene.Source.Inner.JourneyInspectCalls);
    }

    /// <summary>Uses genuine parents and real replacement work/tickets, holding those tickets until cleanup.</summary>
    internal static async Task<OwnerRun> RunDiamondAsync(
        Scene scene,
        Mode mode,
        CancellationToken cancellationToken
    )
    {
        if (scene.Family is not Family.DiamondHistory)
        {
            throw new ArgumentException("The owner protocol requires the declared diamond input.", nameof(scene));
        }

        var diagnostics = CreateDiagnostics(mode);
        var execution = new GraphExecutionScope(
            scene.Options,
            observations: diagnostics.Observations,
            timeProvider: null,
            cancellationToken: cancellationToken);

        var state = CreateDiamondState(scene, mode, execution, diagnostics);

        var agenda = new GraphJourneyAgenda<string, int>(execution, diagnostics: diagnostics);
        var parent = -1;
        var x = -1;
        var old = -1;
        var child = -1;
        var replacement = -1;
        GraphJourneyWork<string, int>? unpublishedWork = null;
        GraphJourney<string, string, int>? journey = null;
        GraphExecutionObservations.Snapshot? before = null;
        GraphExecutionObservations.Snapshot? overlap = null;
        var subset = default(GraphJourneyOwnershipSubset);
        Exception? failure = null;

        try
        {
            parent = state.Initial(CreateNode(A(0)));

            for (var index = 0; index < 48; index++)
            {
                x = AddLiteral(state, parent, scene.Originals[40000 + 4 * index], 2 * index, 0);
                old = AddLiteral(state, x, scene.Originals[40001 + 4 * index], 2 * index, 1);
                child = AddLiteral(state, old, scene.Originals[40002 + 4 * index], 2 * index + 1, 1);
                replacement = AddLiteral(state, parent, scene.Originals[40003 + 4 * index], 2 * index, 1);
                unpublishedWork = new HeldReplacementWork(execution, state, replacement);
                agenda.Add(unpublishedWork);
                unpublishedWork = null;
                state.Prune(replacement);
                failure = ReleaseCaller(state, ref x, failure);
                failure = ReleaseCaller(state, ref old, failure);
                failure = ReleaseCaller(state, ref replacement, failure);
                failure = ReleaseCaller(state, ref parent, failure);
                GraphReadCleanup.Throw(failure);
                parent = child;
                child = -1;
            }

            before = diagnostics.Observations?.Capture();
            journey = GraphJourneyReconstruction.Create(
                scene.Source.Graph,
                state,
                parent,
                scene.Request.ReferenceTimeUtc,
                execution);

            subset = diagnostics.LastOwnership;
            overlap = diagnostics.Observations?.Capture();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = ReleaseCaller(state, ref x, failure);
        failure = ReleaseCaller(state, ref old, failure);
        failure = ReleaseCaller(state, ref child, failure);
        failure = ReleaseCaller(state, ref replacement, failure);
        failure = ReleaseCaller(state, ref parent, failure);
        failure = await GraphReadCleanup.CaptureAsync(unpublishedWork, failure);
        failure = await GraphReadCleanup.CaptureAsync(agenda, failure);
        failure = GraphReadCleanup.Capture(state, failure);

        failure = ReleaseJourney(execution, journey, failure);
        diagnostics.Snapshot = diagnostics.Observations?.Capture();
        GraphReadCleanup.Throw(failure);

        return new OwnerRun(
            mode,
            journey!,
            subset,
            before,
            overlap,
            diagnostics.Snapshot,
            diagnostics,
            execution.RetainedRecords);
    }

    private static Exception? ReleaseJourney(
        GraphExecutionScope execution,
        GraphJourney<string, string, int>? journey,
        Exception? failure
    )
    {
        if (journey is null)
        {
            return failure;
        }

        if (failure is not null)
        {
            journey.Discard();
            execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, journey.Count);
        }

        // WHY: These are the real reconstructed steps; successful handoff ends ownership without clearing them.
        return GraphReadCleanup.Release(execution, journey.Count, failure, GraphRetainedRole.TimedOutputStep);
    }

    private static GraphJourneyStateStore<string, int> CreateDiamondState(
        Scene scene,
        Mode mode,
        GraphExecutionScope execution,
        GraphJourneyDiagnostics diagnostics
    ) => new(execution, StringComparer.Ordinal, scene.Request, Reduction(mode), false, diagnostics);
}
