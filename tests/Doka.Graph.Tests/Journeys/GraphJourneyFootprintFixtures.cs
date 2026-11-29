namespace Doka.Graph.Tests;

/// <summary>Builds seven comparison inputs with literal schedules and independent checks.</summary>
internal static class GraphJourneyFootprintFixtures
{
    internal static Scene LayeredDag()
    {
        var recorder = new Recorder();
        var nodes = new GraphJourneyNodeFacts<string>[130];
        nodes[0] = CreateNode("S");
        nodes[1] = CreateNode("T");
        var edges = new List<JourneyTestEdge<string>>(504);

        for (var layer = 0; layer < 32; layer++)
        {
            for (var column = 0; column < 4; column++)
            {
                nodes[2 + layer * 4 + column] = CreateNode(Layer(layer, column));
            }
        }

        for (var column = 0; column < 4; column++)
        {
            edges.Add(
                Constant(
                    recorder,
                    10000 + column,
                    "S",
                    Layer(0, column),
                    0,
                    1,
                    1));
        }

        for (var layer = 1; layer < 32; layer++)
        {
            for (var from = 0; from < 4; from++)
            {
                for (var to = 0; to < 4; to++)
                {
                    edges.Add(
                        Constant(
                            recorder,
                            20000 + 16 * (layer - 1) + 4 * from + to,
                            Layer(layer - 1, from),
                            Layer(layer, to),
                            4 * layer,
                            4 * layer + 1,
                            1 + from));
                }
            }
        }

        for (var column = 0; column < 4; column++)
        {
            edges.Add(
                Constant(
                    recorder,
                    30000 + column,
                    Layer(31, column),
                    "T",
                    128,
                    129,
                    1));
        }

        return new Scene(
            Family.LayeredDag,
            nodes,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            edges.ToArray(),
            new GraphJourneyRequest(
                Utc(0),
                GraphJourneyStartMode.Exact,
                GraphJourneyWaitMode.Allowed,
                GraphJourneyObjective.EarliestArrival,
                latestArrival: Utc(129),
                edgeAvailabilityRule: GraphEdgeAvailabilityRule.AtDeparture),
            new InputSizes(130, 504, LiteralAvailabilityRows: 504),
            recorder);
    }

    internal static Scene DiamondHistory()
    {
        var recorder = new Recorder();
        var nodes = new List<GraphJourneyNodeFacts<string>>(145);
        var edges = new List<JourneyTestEdge<string>>(192);
        nodes.Add(CreateNode(A(0)));

        for (var index = 0; index < 48; index++)
        {
            nodes.Add(CreateNode(X(index)));
            nodes.Add(CreateNode(B(index)));
            nodes.Add(CreateNode(A(index + 1)));
            edges.Add(
                Constant(
                    recorder,
                    40000 + 4 * index,
                    A(index),
                    X(index),
                    2 * index,
                    2 * index + 1,
                    0));

            edges.Add(
                Constant(
                    recorder,
                    40001 + 4 * index,
                    X(index),
                    B(index),
                    2 * index,
                    2 * index + 1,
                    1));

            edges.Add(
                Constant(
                    recorder,
                    40002 + 4 * index,
                    B(index),
                    A(index + 1),
                    2 * index + 1,
                    2 * index + 2,
                    1));

            edges.Add(
                Constant(
                    recorder,
                    40003 + 4 * index,
                    A(index),
                    B(index),
                    2 * index,
                    2 * index + 1,
                    1));
        }

        return new Scene(
            Family.DiamondHistory,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            nodes.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            edges.ToArray(),
            new GraphJourneyRequest(
                Utc(0),
                GraphJourneyStartMode.Exact,
                GraphJourneyWaitMode.Forbidden,
                GraphJourneyObjective.EarliestArrival),
            new InputSizes(145, 192, LiteralAvailabilityRows: 192),
            recorder);
    }

    internal static Scene NoWaitAntichain()
    {
        var recorder = new Recorder();
        var nodes = new GraphJourneyNodeFacts<string>[128];
        nodes[0] = CreateNode("S");
        nodes[1] = CreateNode("M");
        nodes[2] = CreateNode("T");
        var edges = new JourneyTestEdge<string>[250];

        for (var index = 0; index < 125; index++)
        {
            var spoke = "V" + index.ToString(CultureInfo.InvariantCulture);
            nodes[3 + index] = CreateNode(spoke);
            edges[2 * index] = Constant(
                recorder,
                50000 + 2 * index,
                "S",
                spoke,
                index,
                index + 1,
                1);

            edges[2 * index + 1] = Constant(
                recorder,
                50001 + 2 * index,
                spoke,
                "M",
                index + 1,
                index + 2,
                index + 1);
        }

        return new Scene(
            Family.NoWaitAntichain,
            nodes,
            edges,
            new GraphJourneyRequest(
                Utc(0),
                GraphJourneyStartMode.AtOrAfter,
                GraphJourneyWaitMode.Forbidden,
                GraphJourneyObjective.Fastest,
                maximumTotalWait: TimeSpan.Zero,
                latestFirstDeparture: Utc(124),
                latestArrival: Utc(250)),
            new InputSizes(128, 250, LiteralAvailabilityRows: 250),
            recorder);
    }

    internal static Scene UtcRecurringPhase()
    {
        var recorder = new Recorder();
        var cuts = new GraphJourneyTemporalRange[66];

        for (var index = 0; index < 63; index++)
        {
            var start = 16 * (62 - index);
            cuts[index] = new GraphJourneyTemporalRange(start, start + 8);
        }

        cuts[63] = new GraphJourneyTemporalRange(1009, 1011);
        cuts[64] = new GraphJourneyTemporalRange(1008, 1010);
        cuts[65] = new GraphJourneyTemporalRange(1010, 1012);
        var rawCuts = Availability(recorder, SourceKind.Cuts, 60000, new JourneyLiteralAvailability(cuts));
        var rule = GraphDurationContributionTests.Rule(0, 8, 16, 64);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(2)), TimeSpan.FromTicks(6)),
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(2), Utc(4)), TimeSpan.FromTicks(3)),
            new GraphDurationSection.Affine(new GraphTimeWindow(Utc(4), Utc(8)), TimeSpan.FromTicks(4), Utc(0), -1, 2));

        var edge = new JourneyTestEdge<string>(
            60000,
            "S",
            "T",
            DurationSource: Durations(
                recorder,
                60000,
                new GraphRecurringDurationSource(template, rule, rawCuts)),
            Availability: Availability(
                recorder,
                SourceKind.EdgeAvailability,
                60000,
                new GraphRecurrenceAvailabilitySource(rule, rawCuts)));

        return new Scene(
            Family.UtcPhase,
            [CreateNode("S"), CreateNode("T")],
            [edge],
            new GraphJourneyRequest(
                Utc(0),
                GraphJourneyStartMode.AtOrAfter,
                GraphJourneyWaitMode.Allowed,
                GraphJourneyObjective.EarliestArrival,
                latestFirstDeparture: Utc(1015),
                latestArrival: Utc(1016),
                edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout),
            new InputSizes(
                2,
                1,
                PeriodicRules: 1,
                OccurrencesPerRule: 64,
                TemplateSections: 3,
                RawCuts: 66),
            recorder);
    }

    internal static Scene CalendarGapAndFold()
    {
        var recorder = new Recorder();
        var zone = CalendarTestFixtures.ClockZone();
        var first = CalendarTestFixtures.Utc(2026, 3, 29, 1, 15);
        var last = CalendarTestFixtures.Utc(2026, 10, 25, 1, 15);
        var earlier = CalendarTestFixtures.Utc(2026, 10, 25, 0, 15);
        var gap = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 3, 29),
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromTicks(1)),
            gap: GraphClockGap.ShiftForward,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var fold = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 10, 25),
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromTicks(1)),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var cuts = Availability(
            recorder,
            SourceKind.Cuts,
            70001,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(earlier.Ticks, earlier.Ticks + 1)]));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(Utc(0), Utc(1)),
                TimeSpan.FromTicks(1)));

        JourneyTestEdge<string>[] edges =
        [
            new(
                70000,
                "S",
                "V",
                TimeSpan.FromTicks(1),
                Availability: Availability(
                    recorder,
                    SourceKind.EdgeAvailability,
                    70000,
                    new GraphRecurrenceAvailabilitySource(gap))),
            new(
                70001,
                "V",
                "T",
                DurationSource: Durations(
                    recorder,
                    70001,
                    new GraphRecurringDurationSource(template, fold, cuts)),
                Availability: Availability(
                    recorder,
                    SourceKind.EdgeAvailability,
                    70001,
                    new GraphRecurrenceAvailabilitySource(fold, cuts))),
        ];

        return new Scene(
            Family.CalendarPartners,
            [CreateNode("S"), CreateNode("V"), CreateNode("T")],
            edges,
            new GraphJourneyRequest(
                first,
                GraphJourneyStartMode.Exact,
                GraphJourneyWaitMode.Allowed,
                GraphJourneyObjective.EarliestArrival,
                latestArrival: Utc(last.Ticks + 1),
                edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout),
            new InputSizes(
                3,
                2,
                CalendarRules: 2,
                OccurrencesPerRule: 1,
                TemplateSections: 1,
                RawCuts: 1,
                ZoneSnapshots: 1,
                ZoneRules: zone.Rules.Length,
                ZoneOffsets: zone.Offsets.Length),
            recorder);
    }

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
                Availability(
                    recorder,
                    SourceKind.NodeAvailability,
                    0,
                    new JourneyLiteralAvailability(windows),
                    "T"));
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
                    DurationSource: Durations(
                        recorder,
                        90000,
                        new GraphRecurringDurationSource(template, rule, cuts)),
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

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            scene.Request,
            Reduction(mode),
            false,
            diagnostics);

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

        if (journey is not null)
        {
            if (failure is not null)
            {
                journey.Discard();
                execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, journey.Count);
            }

            // WHY: These are the real reconstructed steps; successful handoff ends ownership without clearing them.
            failure = GraphReadCleanup.Release(execution, journey.Count, failure, GraphRetainedRole.TimedOutputStep);
        }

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

    private static int AddLiteral(
        GraphJourneyStateStore<string, int> state,
        int parent,
        Original original,
        long departure,
        long duration
    )
    {
        ref readonly var prefix = ref state.Borrow(parent);
        if (!StringComparer.Ordinal.Equals(original.From, prefix.Node.Inspection.CanonicalKey)
            || prefix.Arrival != departure)
        {
            throw new InvalidOperationException("The literal edge must continue its genuine no-wait parent.");
        }

        var arrival = checked(departure + duration);
        var first = prefix.IsInitial
            ? departure
            : prefix.FirstDeparture;

        var waiting = checked(prefix.TotalWait
            + (prefix.IsInitial
                ? 0
                : departure - prefix.Arrival));

        var hops = checked(prefix.Hops + 1);
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                original.To,
                original.Key,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            CreateNode(original.To),
            TimeSpan.FromTicks(duration));

        var index = state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);

        if (index < 0)
        {
            throw new InvalidOperationException("The declared genuine prefix was unexpectedly rejected.");
        }

        return index;
    }

    private static Exception? ReleaseCaller(
        GraphJourneyStateStore<string, int> state,
        ref int index,
        Exception? primary
    )
    {
        var owned = index;
        index = -1;

        return owned < 0
            ? primary
            : state.CaptureRelease(owned, primary);
    }

    /// <summary>Checks final owners before outcomes; recorder overflow is an explicit measurement failure.</summary>
    internal static void AssertClosed(
        TerminalRun run
    )
    {
        Assert.Equal(0, run.FinalRetained);
        Assert.Equal(0, run.LiveEdgeCursors);
        Assert.Equal(2, run.Inspections);
        Assert.True(run.Io.IsValid, "The bounded test recorder overflowed or received inconsistent lifecycle data.");
        Assert.Equal(0, run.Io.DroppedCalls);

        foreach (var source in run.Io.Sources)
        {
            Assert.Equal(0, source.LiveCursors);
        }

        AssertLedger(run.Mode, run.Diagnostics.Snapshot);
    }

    /// <summary>Checks literal terminal semantics in O(witness length), without production semantic helpers.</summary>
    internal static void AssertTerminal(
        Scene scene,
        TerminalRun run
    )
    {
        AssertClosed(run);

        if (scene.Family is Family.UnknownTail)
        {
            Assert.Null(run.Result);
            Assert.Null(run.Exploration);
            Assert.Equal(
                GraphJourneyFailureReason.ArrivalNotRepresentable,
                Assert.IsType<GraphJourneyException>(run.Error)
                    .JourneyReason);

            return;
        }

        if (scene.Family is Family.Failure)
        {
            AssertFailure(scene, run);

            return;
        }

        Assert.Null(run.Error);
        var result = Assert.IsType<GraphJourneyResult<string, string, int>>(run.Result);

        if (scene.Family is Family.NoWaitAntichain or Family.CertifiedNativeEnd)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Journey);

            if (scene.Family is Family.NoWaitAntichain)
            {
                Assert.Equal(0, run.Diagnostics.Dominated);
                Assert.Equal(0, run.Diagnostics.Plateaus);
                Assert.False(run.Diagnostics.TranslationUsed);

                if (run.Diagnostics.Snapshot is { } snapshot)
                {
                    if (run.Mode is Mode.ObservedNone)
                    {
                        Assert.Equal(
                            0,
                            snapshot.Role(GraphRetainedRole.DominanceBucket)
                                .Acquired);

                        Assert.Equal(
                            0,
                            snapshot.Role(GraphRetainedRole.DominanceEntry)
                                .Acquired);
                    }
                    else
                    {
                        Assert.True(
                            snapshot.Role(GraphRetainedRole.DominanceBucket)
                                .Acquired
                            > 0);

                        Assert.True(
                            snapshot.Role(GraphRetainedRole.DominanceEntry)
                                .Acquired
                            > 0);

                        Assert.True(snapshot.Work(GraphObservationMetric.DominanceComparisons) > 0);
                    }
                }
            }

            return;
        }

        Assert.True(result.IsOptimal);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        AssertOriginals(scene, journey, "S", "T");

        switch (scene.Family)
        {
            case Family.LayeredDag:
                AssertLayered(journey);

                break;
            case Family.UtcPhase:
                var utcStep = Assert.Single(journey);
                Assert.Equal(60000, utcStep.Edge.Key);
                Assert.Equal(1012, utcStep.DepartureUtc.Ticks);
                Assert.Equal(1014, journey.ArrivalUtc.Ticks);
                Assert.Equal(1012, journey.InitialDelay.Ticks);
                Assert.Equal(0, journey.TotalWaiting.Ticks);
                Assert.Equal(Ceiling(8 - (utcStep.DepartureUtc.Ticks - 1008), 2), utcStep.Duration.Ticks);

                break;
            case Family.CalendarPartners:
                AssertCalendar(journey);

                break;
            case Family.WideRaw:
                var wideStep = Assert.Single(journey);
                Assert.Equal(80000, wideStep.Edge.Key);
                Assert.Equal(0, wideStep.DepartureUtc.Ticks);
                Assert.Equal(1, journey.ArrivalUtc.Ticks);
                Assert.Equal(1, journey.Duration.Ticks);
                var origin = -(BigInteger.One << 100);
                Assert.Equal(BigInteger.One, origin + 1 + (0 - origin));

                if (run.Diagnostics.Snapshot is { } snapshot)
                {
                    Assert.Equal(
                        13,
                        snapshot.Magnitude(GraphObservationNumeric.DurationOrigin)
                            .MaximumSignedBytes);

                    Assert.Equal(
                        13,
                        snapshot.Magnitude(GraphObservationNumeric.DurationCoefficient)
                            .MaximumSignedBytes);

                    Assert.True(snapshot.Work(GraphObservationMetric.PreparedSectionsScanned) >= 128);
                    Assert.True(snapshot.Work(GraphObservationMetric.DurationAgreementChecks) > 0);
                }

                break;
            case Family.DiamondHistory:
            case Family.NoWaitAntichain:
            case Family.CertifiedNativeEnd:
            case Family.UnknownTail:
            case Family.Failure:
            default:
                // WHY: These outcomes use owner-specific assertions or return before terminal-witness checks.
                throw new InvalidOperationException("This family is an owner protocol rather than a terminal proof.");
        }
    }

    internal static void AssertDiamond(
        Scene scene,
        OwnerRun run
    )
    {
        Assert.Equal(0, run.FinalRetained);
        AssertLedger(run.Mode, run.Final);
        AssertOriginals(scene, run.Journey, A(0), A(48));
        Assert.Equal(144, run.Journey.Count);
        Assert.Equal(96, run.Journey.ArrivalUtc.Ticks);
        Assert.Equal(0, run.Journey.FirstDepartureUtc!.Value.Ticks);
        Assert.Equal(0, run.Journey.TotalWaiting.Ticks);

        for (var index = 0; index < 48; index++)
        {
            var offset = 3 * index;
            Assert.Equal(40000 + 4 * index, run.Journey[offset].Edge.Key);
            Assert.Equal(40001 + 4 * index, run.Journey[offset + 1].Edge.Key);
            Assert.Equal(40002 + 4 * index, run.Journey[offset + 2].Edge.Key);
            Assert.Equal(2 * index, run.Journey[offset].DepartureUtc.Ticks);
            Assert.Equal(2 * index, run.Journey[offset].ArrivalUtc.Ticks);
            Assert.Equal(2 * index, run.Journey[offset + 1].DepartureUtc.Ticks);
            Assert.Equal(2 * index + 1, run.Journey[offset + 1].ArrivalUtc.Ticks);
            Assert.Equal(2 * index + 1, run.Journey[offset + 2].DepartureUtc.Ticks);
            Assert.Equal(2 * index + 2, run.Journey[offset + 2].ArrivalUtc.Ticks);
        }

        if (run.Mode is not Mode.UnobservedAll)
        {
            Assert.Equal(GraphJourneyOwnershipBoundary.BeforeOutput, run.BeforeOutputOwnership.Boundary);
            Assert.Equal(193, run.BeforeOutputOwnership.LivePayloads);
            Assert.Equal(144, run.BeforeOutputOwnership.CurrentPayloads);
            Assert.Equal(1, run.BeforeOutputOwnership.InitialPayloads);
            Assert.Equal(48, run.BeforeOutputOwnership.NoncurrentPayloads);
            Assert.Equal(144, run.BeforeOutputOwnership.MaximumParentDepth);
            Assert.Equal(
                193,
                run.BeforeOutput!.Role(GraphRetainedRole.LabelPayload)
                    .Current);

            Assert.Equal(
                0,
                run.BeforeOutput.Role(GraphRetainedRole.TimedOutputStep)
                    .Current);

            Assert.Equal(
                193,
                run.WithOutput!.Role(GraphRetainedRole.LabelPayload)
                    .Current);

            Assert.Equal(
                144,
                run.WithOutput.Role(GraphRetainedRole.TimedOutputStep)
                    .Current);

            Assert.Equal(
                48,
                run.WithOutput.Role(GraphRetainedRole.StateWork)
                    .Current);

            Assert.Equal(
                48,
                run.WithOutput.Role(GraphRetainedRole.AgendaTicket)
                    .Current);
        }
    }

    private static void AssertFailure(
        Scene scene,
        TerminalRun run
    )
    {
        var control = scene.Failure!;
        Assert.Null(run.Result);

        switch (control.Case)
        {
            case FailureCase.Read:
                Assert.Same(control.ReadMarker, run.Error);

                break;
            case FailureCase.ReadAndCleanup:
                var errors = Assert
                    .IsType<AggregateException>(run.Error)
                    .Flatten()
                    .InnerExceptions;

                Assert.Equal(2, errors.Count);
                Assert.Same(control.ReadMarker, errors[0]);
                Assert.Same(control.CleanupMarker, errors[1]);

                break;
            case FailureCase.Cancellation:
                Assert.Equal(
                    control.OperationToken,
                    Assert.IsType<OperationCanceledException>(run.Error, exactMatch: false)
                        .CancellationToken);

                break;
            case FailureCase.TransitionBudget:
                Assert.Null(run.Error);
                var exploration = Assert.IsType<GraphJourneyExploration<string, string, int>>(run.Exploration);
                Assert.False(exploration.IsComplete);
                Assert.Null(exploration.Result);
                Assert.Null(exploration.Incumbent);
                Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
                Assert.Equal(1, run.Examined);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scene));
        }
    }

    private static void AssertLayered(
        GraphJourney<string, string, int> journey
    )
    {
        Assert.Equal(33, journey.Count);
        Assert.Equal(0, journey.FirstDepartureUtc!.Value.Ticks);
        Assert.Equal(129, journey.ArrivalUtc.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
        var column = journey[0].Edge.Key - 10000;
        Assert.InRange(column, 0, 3);
        Assert.Equal(Layer(0, column), journey[0].To.Key);
        Assert.Equal(0, journey[0].DepartureUtc.Ticks);
        Assert.Equal(1, journey[0].ArrivalUtc.Ticks);

        for (var layer = 1; layer < 32; layer++)
        {
            var step = journey[layer];
            var local = step.Edge.Key - 20000 - 16 * (layer - 1);
            Assert.InRange(local, 0, 15);
            Assert.Equal(column, local / 4);
            Assert.Equal(Layer(layer - 1, column), step.From.Key);
            Assert.Equal(4 * layer, step.DepartureUtc.Ticks);
            Assert.Equal(1 + column, step.Duration.Ticks);
            column = local % 4;
            Assert.Equal(Layer(layer, column), step.To.Key);
        }

        Assert.Equal(30000 + column, journey[32].Edge.Key);
        Assert.Equal(Layer(31, column), journey[32].From.Key);
        Assert.Equal(128, journey[32].DepartureUtc.Ticks);
        Assert.Equal(1, journey[32].Duration.Ticks);

        // WHY: Tied routes have different waiting;96 is the all-zero-column sample, not a solver tie-break contract.
    }

    private static void AssertCalendar(
        GraphJourney<string, string, int> journey
    )
    {
        var first = CalendarTestFixtures.Utc(2026, 3, 29, 1, 15)
            .Ticks;

        var second = CalendarTestFixtures.Utc(2026, 10, 25, 1, 15)
            .Ticks;

        Assert.Equal(2, journey.Count);
        Assert.Equal(70000, journey[0].Edge.Key);
        Assert.Equal(70001, journey[1].Edge.Key);
        Assert.Equal(first, journey[0].DepartureUtc.Ticks);
        Assert.Equal(first + 1, journey[0].ArrivalUtc.Ticks);
        Assert.Equal(second, journey[1].DepartureUtc.Ticks);
        Assert.Equal(second + 1, journey.ArrivalUtc.Ticks);
        Assert.Equal(210 * TimeSpan.TicksPerDay + 1, journey.Duration.Ticks);
        Assert.Equal(210 * TimeSpan.TicksPerDay - 1, journey.TotalWaiting.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
    }

    /// <summary>Checks raw original identity and visit arithmetic after every operation owner has ended.</summary>
    private static void AssertOriginals(
        Scene scene,
        GraphJourney<string, string, int> journey,
        string start,
        string target
    )
    {
        Assert.Equal(start, journey.Start.Key);
        Assert.Equal(target, journey.End.Key);
        Assert.Equal(scene.Request.ReferenceTimeUtc, journey.ReferenceTimeUtc);
        long totalWait = 0;
        var previousNode = start;
        long? previousArrival = null;

        // WHY: Validate each indexed journey step against the previous canonical node and arrival.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < journey.Count; index++)
        {
            var step = journey[index];
            Assert.True(scene.Originals.TryGetValue(step.Edge.Key, out var original));
            Assert.Equal(previousNode, original.From);
            Assert.Equal(original.From, step.From.Key);
            Assert.Equal(original.To, step.To.Key);
            Assert.Equal(original.From, step.Edge.Source);
            Assert.Equal(original.To, step.Edge.Target);
            Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            Assert.Equal(scene.Source.Graph, step.Edge.Graph);
            Assert.False(step.IsReversed);
            Assert.Equal(scene.Source.Graph, step.From.Graph);
            Assert.Equal(scene.Source.Graph, step.To.Graph);
            Assert.Equal(previousArrival ?? step.DepartureUtc.Ticks, step.VisitArrivalUtc.Ticks);
            Assert.True(step.DepartureUtc.Ticks >= step.VisitArrivalUtc.Ticks);
            Assert.True(step.ArrivalUtc.Ticks >= step.DepartureUtc.Ticks);
            totalWait = checked(totalWait + step.DepartureUtc.Ticks - step.VisitArrivalUtc.Ticks);
            previousNode = original.To;
            previousArrival = step.ArrivalUtc.Ticks;
        }

        Assert.Equal(totalWait, journey.TotalWaiting.Ticks);
    }

    internal static void AssertLedger(
        Mode mode,
        GraphExecutionObservations.Snapshot? snapshot
    )
    {
        if (mode is Mode.UnobservedAll)
        {
            Assert.Null(snapshot);

            return;
        }

        Assert.NotNull(snapshot);
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, snapshot.ObservedPeak);
        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        foreach (var capacity in snapshot.Capacities)
        {
            Assert.Equal(0, capacity.Current);
        }
    }

    private static GraphJourneyDiagnostics CreateDiagnostics(
        Mode mode
    ) => new()
    {
        Observations = mode is Mode.UnobservedAll
            ? null
            : new GraphExecutionObservations(),
    };

    private static GraphJourneyReduction Reduction(
        Mode mode
    ) => mode is Mode.ObservedNone
        ? GraphJourneyReduction.None
        : GraphJourneyReduction.All;

    private static JourneyTestEdge<string> Constant(
        Recorder recorder,
        int key,
        string from,
        string to,
        long start,
        long end,
        long duration
    ) => new(
        key,
        from,
        to,
        TimeSpan.FromTicks(duration),
        Availability: Availability(
            recorder,
            SourceKind.EdgeAvailability,
            key,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(start, end)])));

    /// <summary>Wraps an actual temporal input, also used by the existing comparison source builder.</summary>
    internal static IGraphJourneyAvailabilitySource Availability(
        Recorder recorder,
        SourceKind kind,
        int edge,
        IGraphJourneyAvailabilitySource source,
        string node = ""
    ) => new RecordingAvailability(source, recorder, new Address(kind, node, edge));

    /// <summary>Preserves the actual duration producer and the consumer's requested batch maxima.</summary>
    internal static IGraphDurationContributionSource Durations(
        Recorder recorder,
        int edge,
        IGraphDurationContributionSource source
    ) => new RecordingDurations(source, recorder, new Address(SourceKind.Duration, "", edge));

    private static GraphJourneyNodeFacts<string> CreateNode(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static string Layer(
        int layer,
        int column
    ) => "L" + layer.ToString(CultureInfo.InvariantCulture) + ":" + column.ToString(CultureInfo.InvariantCulture);

    private static string A(
        int index
    ) => "A" + index.ToString(CultureInfo.InvariantCulture);

    private static string X(
        int index
    ) => "X" + index.ToString(CultureInfo.InvariantCulture);

    private static string B(
        int index
    ) => "B" + index.ToString(CultureInfo.InvariantCulture);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    /// <summary>Independent integer ceiling for the finite positive FP04 raw numerator.</summary>
    private static long Ceiling(
        long numerator,
        long denominator
    ) => numerator / denominator
        + (numerator % denominator == 0
            ? 0
            : 1);

    internal enum Family
    {
        LayeredDag,
        DiamondHistory,
        NoWaitAntichain,
        UtcPhase,
        CalendarPartners,
        WideRaw,
        CertifiedNativeEnd,
        UnknownTail,
        Failure,
    }

    internal enum Mode
    {
        ObservedNone,
        ObservedAll,
        UnobservedAll,
    }

    internal enum FailureCase
    {
        Read,
        ReadAndCleanup,
        Cancellation,
        TransitionBudget,
    }

    // WHY: System.Text.Json reads these properties for the footprint report.
    /// <summary>Separates immutable pre-query declarations from observed query copies and preparation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal readonly record struct InputSizes(
        int Nodes,
        int Edges,
        int PeriodicRules = 0,
        int CalendarRules = 0,
        long? OccurrencesPerRule = null,
        int TemplateSections = 0,
        int RawCuts = 0,
        int ZoneSnapshots = 0,
        int ZoneRules = 0,
        int ZoneOffsets = 0,
        int RawDurationRows = 0,
        int LiteralAvailabilityRows = 0
    );

    /// <summary>Stores only declared original identity; the validator derives each family's literal timing.</summary>
    internal readonly record struct Original(
        int Key,
        string From,
        string To
    );

    /// <summary>Owns fixture instrumentation; disposal closes its optional test cancellation source.</summary>
    internal sealed class Scene : IDisposable
    {
        internal Scene(
            Family family,
            GraphJourneyNodeFacts<string>[] nodes,
            JourneyTestEdge<string>[] edges,
            GraphJourneyRequest request,
            InputSizes input,
            Recorder recorder,
            FailureControl? failure = null
        )
        {
            Family = family;
            Request = request;
            Input = input;
            Recorder = recorder;
            Failure = failure;
            Originals = new Dictionary<int, Original>(edges.Length);

            foreach (var edge in edges)
            {
                Originals.Add(edge.Key, new Original(edge.Key, edge.Source, edge.Target));
            }

            Source = new RecordingSource(
                new GraphJourneyReadSourceFixture<string>(nodes, edges)
                {
                    BatchSize = 4,
                },
                recorder);
        }

        internal Family Family { get; }
        internal GraphJourneyRequest Request { get; }
        internal InputSizes Input { get; }
        internal Dictionary<int, Original> Originals { get; }
        internal RecordingSource Source { get; }
        internal Recorder Recorder { get; }
        internal FailureControl? Failure { get; }

        /// <summary>Only the failure-budget variant changes the common cardinal bounds.</summary>
        internal GraphQueryOptions Options => new()
        {
            MaxExaminedTransitions = Failure?.Case is FailureCase.TransitionBudget
                ? 1
                : 1_000_000,
            MaxRetainedSearchStates = 100_000,
        };

        public void Dispose() => Failure?.Dispose();
    }

    /// <summary>Retains authentic errors for identity checks; reports are separate data copies.</summary>
    internal sealed record TerminalRun(
        Mode Mode,
        GraphJourneyResult<string, string, int>? Result,
        GraphJourneyExploration<string, string, int>? Exploration,
        Exception? Error,
        GraphJourneyDiagnostics Diagnostics,
        RecorderReport Io,
        long? FinalRetained,
        long? Examined,
        int LiveEdgeCursors,
        int Inspections
    );

    /// <summary>Reports real component lifetime, explicitly without a terminal optimum claim or source I/O.</summary>
    internal sealed record OwnerRun(
        Mode Mode,
        GraphJourney<string, string, int> Journey,
        GraphJourneyOwnershipSubset BeforeOutputOwnership,
        GraphExecutionObservations.Snapshot? BeforeOutput,
        GraphExecutionObservations.Snapshot? WithOutput,
        GraphExecutionObservations.Snapshot? Final,
        GraphJourneyDiagnostics Diagnostics,
        long? FinalRetained
    );

    private sealed class HeldReplacementWork : GraphJourneyWork<string, int>
    {
        public HeldReplacementWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent
        )
            : base(
                execution,
                state,
                parent,
                new GraphJourneyPriority(
                    state.Borrow(parent)
                        .Arrival,
                    state.Borrow(parent)
                        .Hops),
                GraphRetainedRole.StateWork) { }
    }

    internal enum SourceKind
    {
        Edges,
        NodeAvailability,
        EdgeAvailability,
        Duration,
        Cuts,
        Count,
    }

    internal enum CallStage
    {
        Open,
        Read,
        Cleanup,
    }

    internal enum CallStatus
    {
        Pending,
        Success,
        Eof,
        Failure,
    }

    /// <summary>Identifies a literal test input, never a provider connection or production registry.</summary>
    internal readonly record struct Address(
        SourceKind Kind,
        string Node,
        int Edge
    );

    /// <summary>Records one actual call and complete demand; delegated maximum0 means no read was delegated.</summary>
    internal readonly record struct Call(
        Address Source,
        long Cursor,
        CallStage Stage,
        GraphTickRange? Demand,
        GraphTraversalDirection? Direction,
        int RequestedMaximum,
        int DelegatedMaximum,
        int ReturnedRows,
        CallStatus Status
    );

    internal readonly record struct SourceCounts(
        SourceKind Kind,
        long Opens,
        long Reads,
        long Eofs,
        long Rows,
        long Cleanups,
        long LiveCursors,
        long OpenFailures,
        long ReadFailures,
        long CleanupFailures
    );

    // WHY: System.Text.Json reads these properties for the footprint report.
    /// <summary>Labels test-only demand analysis and scratch separately from production collector costs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal readonly record struct DemandSummary(
        long RepeatedDemands,
        long OverlappingPairs,
        int CallsInspected,
        int TemporalOpenRangesSorted,
        int Groups,
        int MaximumEndpointCapacity
    );

    /// <summary>Owns copied I/O data; arrays contain no scope, cursor, source or exception reference.</summary>
    internal sealed class RecorderReport
    {
        private readonly Call[] _calls;
        private readonly SourceCounts[] _sources;

        internal RecorderReport(
            bool valid,
            long dropped,
            Call[] calls,
            SourceCounts[] sources,
            int capacity,
            long completionUpdates,
            long captureEntriesCopied,
            DemandSummary summary
        )
        {
            IsValid = valid;
            DroppedCalls = dropped;
            _calls = calls;
            _sources = sources;
            LogCapacitySlots = capacity;
            CompletionUpdates = completionUpdates;
            CaptureEntriesCopied = captureEntriesCopied;
            Demands = summary;
        }

        internal bool IsValid { get; }
        internal long DroppedCalls { get; }
        internal ReadOnlySpan<Call> Calls => _calls;
        internal ReadOnlySpan<SourceCounts> Sources => _sources;
        internal int LogCapacitySlots { get; }
        internal long CompletionUpdates { get; }
        internal long CaptureEntriesCopied { get; }
        internal DemandSummary Demands { get; }
    }

    /// <summary>Records at most32768 call tuples per execution; overflow invalidates only reporting.</summary>
    /// <remarks>Single-consumer; capture after completion or while the explicit gate holds the query.</remarks>
    internal sealed class Recorder
    {
        internal const int MaximumCalls = 32768;
        internal const int FixedCounterLongCells = (int)SourceKind.Count * 9;
        private readonly List<Call> _calls = [];
        private readonly long[] _counts = new long[FixedCounterLongCells];
        private long _captureEntries;
        private long _completions;
        private long _dropped;
        private long _nextCursor;
        private bool _valid = true;

        internal int Begin(
            Address source,
            CallStage stage,
            GraphTickRange? demand,
            GraphTraversalDirection? direction,
            int requestedMaximum,
            ref long cursor
        )
        {
            var offset = (int)source.Kind * 9;

            if (stage is CallStage.Open)
            {
                Add(ref _nextCursor, 1);
                cursor = _nextCursor;
                Add(ref _counts[offset], 1);
            }
            else
            {
                Add(
                    ref _counts[offset
                        + (stage is CallStage.Read
                            ? 1
                            : 4)],
                    1);
            }

            if (_calls.Count == MaximumCalls)
            {
                _valid = false;
                Add(ref _dropped, 1);

                return -1;
            }

            var index = _calls.Count;
            _calls.Add(
                new Call(
                    source,
                    cursor,
                    stage,
                    demand,
                    direction,
                    requestedMaximum,
                    0,
                    0,
                    CallStatus.Pending));

            return index;
        }

        internal void Delegating(
            int index,
            int maximum
        )
        {
            if (index >= 0)
            {
                _calls[index] = _calls[index] with { DelegatedMaximum = maximum };
            }
        }

        internal void Finish(
            int index,
            Address source,
            CallStage stage,
            CallStatus status,
            int rows = 0
        )
        {
            Add(ref _completions, 1);
            var offset = (int)source.Kind * 9;

            if (stage is CallStage.Open
                && status is CallStatus.Success)
            {
                Add(ref _counts[offset + 5], 1);
            }
            else if (stage is CallStage.Read)
            {
                Add(ref _counts[offset + 3], rows);

                if (status is CallStatus.Eof)
                {
                    Add(ref _counts[offset + 2], 1);
                }
            }
            else if (stage is CallStage.Cleanup)
            {
                if (_counts[offset + 5] == 0)
                {
                    _valid = false;
                }
                else
                {
                    _counts[offset + 5]--;
                }
            }

            if (status is CallStatus.Failure)
            {
                Add(
                    ref _counts[offset
                        + stage switch
                        {
                            CallStage.Open => 6,
                            CallStage.Read => 7,
                            _ => 8,
                        }],
                    1);
            }

            if (index >= 0)
            {
                _calls[index] = _calls[index] with
                {
                    Status = status,
                    ReturnedRows = rows,
                };
            }
        }

        internal RecorderReport Capture()
        {
            var sources = new SourceCounts[(int)SourceKind.Count];

            for (var index = 0; index < sources.Length; index++)
            {
                var offset = index * 9;
                sources[index] = new SourceCounts(
                    (SourceKind)index,
                    _counts[offset],
                    _counts[offset + 1],
                    _counts[offset + 2],
                    _counts[offset + 3],
                    _counts[offset + 4],
                    _counts[offset + 5],
                    _counts[offset + 6],
                    _counts[offset + 7],
                    _counts[offset + 8]);
            }

            Add(ref _captureEntries, _calls.Count + sources.Length);

            return new RecorderReport(
                _valid,
                _dropped,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _calls.ToArray(),
                sources,
                _calls.Capacity,
                _completions,
                _captureEntries,
                Summarize());
        }

        private DemandSummary Summarize()
        {
            var groups = new Dictionary<Address, List<GraphTickRange>>();
            var temporal = 0;

            // WHY: Scan the indexed recorder calls in order while updating the source-specific demand ledger.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _calls.Count; index++)
            {
                var call = _calls[index];

                if (call.Stage is not CallStage.Open
                    || call.Demand is not { } demand)
                {
                    continue;
                }

                if (!groups.TryGetValue(call.Source, out var ranges))
                {
                    ranges = [];
                    groups.Add(call.Source, ranges);
                }

                ranges.Add(demand);
                temporal++;
            }

            long repeated = 0;
            long overlaps = 0;
            var peakCapacity = 0;

            foreach (var ranges in groups.Values)
            {
                ranges.Sort(static (left, right) => left.StartInclusive != right.StartInclusive
                    ? left.StartInclusive.CompareTo(right.StartInclusive)
                    : left.EndExclusive.CompareTo(right.EndExclusive));

                var seen = new HashSet<GraphTickRange>();
                var ends = new PriorityQueue<long, long>();

                // WHY: Process the sorted indexed demands while maintaining duplicate and active-end state.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < ranges.Count; index++)
                {
                    var range = ranges[index];

                    if (!seen.Add(range))
                    {
                        repeated++;
                    }

                    if (range.StartInclusive == range.EndExclusive)
                    {
                        continue;
                    }

                    while (ends.TryPeek(out var end, out _)
                        && end <= range.StartInclusive)
                    {
                        ends.Dequeue();
                    }

                    overlaps += ends.Count;
                    ends.Enqueue(range.EndExclusive, range.EndExclusive);
                    peakCapacity = Math.Max(peakCapacity, ends.Capacity);
                }
            }

            return new DemandSummary(repeated, overlaps, _calls.Count, temporal, groups.Count, peakCapacity);
        }

        private void Add(
            ref long count,
            long increase
        )
        {
            if (increase < 0
                || increase > long.MaxValue - count)
            {
                _valid = false;
            }
            else
            {
                count += increase;
            }
        }
    }

    /// <summary>Exposes the second-read gate/markers without forging batches or coverage certificates.</summary>
    internal sealed class FailureControl : IDisposable
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly TaskCompletionSource? _release;

        private readonly TaskCompletionSource? _started;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly CancellationToken _testToken;
        private bool _cleanupClaimed;

        internal FailureControl(
            FailureCase variant,
            CancellationToken cancellationToken
        )
        {
            if (variant is not (FailureCase.Read
                or FailureCase.ReadAndCleanup
                or FailureCase.Cancellation
                or FailureCase.TransitionBudget))
            {
                throw new ArgumentOutOfRangeException(nameof(variant));
            }

            Case = variant;
            _testToken = cancellationToken;

            if (variant is FailureCase.Cancellation)
            {
                _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else if (variant is FailureCase.Read or FailureCase.ReadAndCleanup)
            {
                ReadMarker = new InvalidOperationException("The arranged second cut read failed.");
                CleanupMarker = variant is FailureCase.ReadAndCleanup
                    ? new IOException("The independently arranged cut cleanup failed.")
                    : null;
            }
        }

        internal FailureCase Case { get; }
        internal InvalidOperationException? ReadMarker { get; }
        internal IOException? CleanupMarker { get; }
        internal CancellationToken OperationToken => _cancellation?.Token ?? _testToken;

        /// <summary>Await with the test token; inspect scope ownership before canceling the operation.</summary>
        internal Task ReadStarted => _started?.Task
            ?? throw new InvalidOperationException("Only the cancellation fixture has a read gate.");

        public void Dispose() => _cancellation?.Dispose();

        internal void CancelOperation() => _cancellation!.Cancel();
        internal void ReleaseRead() => _release!.TrySetResult();

        internal async ValueTask BeforeSecondReadAsync(
            CancellationToken cancellationToken
        )
        {
            if (Case is FailureCase.Cancellation)
            {
                _started!.TrySetResult();
                await _release!.Task.WaitAsync(cancellationToken);
            }
            else if (ReadMarker is { } failure)
            {
                throw failure;
            }
        }

        internal Exception? ClaimCleanupFailure()
        {
            if (_cleanupClaimed)
            {
                return null;
            }

            _cleanupClaimed = true;

            return CleanupMarker;
        }
    }

    /// <summary>Forwards canonical identity/read semantics and records actual OUTER adjacency calls only.</summary>
    internal sealed class RecordingSource : IGraphJourneyReadSource<string, string, int>
    {
        private readonly Recorder _recorder;

        internal RecordingSource(
            GraphJourneyReadSourceFixture<string> inner,
            Recorder recorder
        )
        {
            Inner = inner;
            _recorder = recorder;
        }

        internal GraphJourneyReadSourceFixture<string> Inner { get; }
        public GraphReference<string> Graph => Inner.Graph;
        public GraphRules Rules => Inner.Rules;
        public IEqualityComparer<string> NodeComparer => Inner.NodeComparer;
        public IEqualityComparer<int> EdgeComparer => Inner.EdgeComparer;
        public bool IsTimeTranslationInvariant => Inner.IsTimeTranslationInvariant;

        public ValueTask<GraphNodeInspection<string>> InspectNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.InspectNodeAsync(key, execution, cancellationToken);

        public ValueTask<IGraphEdgeCursor<string, int>> OpenEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

        public ValueTask<GraphJourneyNodeFacts<string>> InspectJourneyNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => Inner.InspectJourneyNodeAsync(key, execution, cancellationToken);

        public async ValueTask<IGraphJourneyEdgeCursor<string, int>> OpenJourneyEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var source = new Address(SourceKind.Edges, canonicalNode, 0);
            long cursor = 0;
            var call = _recorder.Begin(source, CallStage.Open, null, direction, 0, ref cursor);

            try
            {
                var inner = await Inner.OpenJourneyEdgesAsync(canonicalNode, direction, execution, cancellationToken);
                _recorder.Finish(call, source, CallStage.Open, CallStatus.Success);

                return new RecordingEdges(inner, _recorder, source, cursor, direction);
            }
            catch
            {
                _recorder.Finish(call, source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }

    private sealed class RecordingEdges : IGraphJourneyEdgeCursor<string, int>
    {
        private readonly long _cursor;
        private readonly GraphTraversalDirection _direction;
        private readonly IGraphJourneyEdgeCursor<string, int> _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;

        public RecordingEdges(
            IGraphJourneyEdgeCursor<string, int> inner,
            Recorder recorder,
            Address source,
            long cursor,
            GraphTraversalDirection direction
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _cursor = cursor;
            _direction = direction;
        }

        public async ValueTask<GraphJourneyEdgeBatch<string, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, null, _direction, 0, ref id);

            try
            {
                var batch = await _inner.ReadAsync(cancellationToken);
                _recorder.Finish(
                    call,
                    _source,
                    CallStage.Read,
                    batch is null
                        ? CallStatus.Eof
                        : CallStatus.Success,
                    batch?.Count ?? 0);

                return batch;
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Read, CallStatus.Failure);

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Cleanup, null, _direction, 0, ref id);
            Exception? failure = null;

            try
            {
                await _inner.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

            _recorder.Finish(
                call,
                _source,
                CallStage.Cleanup,
                failure is null
                    ? CallStatus.Success
                    : CallStatus.Failure);

            GraphReadCleanup.Throw(failure);
        }
    }

    /// <summary>Records true source calls; only FP07 explicitly caps delegated cut reads to one actual row.</summary>
    private sealed class RecordingAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly FailureControl? _control;
        private readonly IGraphJourneyAvailabilitySource _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        public RecordingAvailability(
            IGraphJourneyAvailabilitySource inner,
            Recorder recorder,
            Address source,
            FailureControl? control = null
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _control = control;
        }

        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            long cursor = 0;
            var call = _recorder.Begin(_source, CallStage.Open, demand, null, 0, ref cursor);

            try
            {
                var opened = await _inner.OpenAsync(demand, execution, cancellationToken);
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Success);

                return new AvailabilityCursor(opened, _recorder, _source, demand, cursor, _control);
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }

    private sealed class AvailabilityCursor : IGraphJourneyAvailabilityCursor
    {
        private readonly FailureControl? _control;
        private readonly long _cursor;
        private readonly GraphTickRange _demand;
        private readonly IGraphJourneyAvailabilityCursor _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;
        private int _reads;

        public AvailabilityCursor(
            IGraphJourneyAvailabilityCursor inner,
            Recorder recorder,
            Address source,
            GraphTickRange demand,
            long cursor,
            FailureControl? control
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _demand = demand;
            _cursor = cursor;
            _control = control;
        }

        public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

        public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, _demand, null, maximumWindows, ref id);

            try
            {
                if (++_reads == 2
                    && _control is not null)
                {
                    await _control.BeforeSecondReadAsync(cancellationToken);
                }

                var delegated = _control is null
                    ? maximumWindows
                    : Math.Min(1, maximumWindows);

                _recorder.Delegating(call, delegated);
                var batch = await _inner.ReadAsync(delegated, cancellationToken);
                _recorder.Finish(
                    call,
                    _source,
                    CallStage.Read,
                    batch is null
                        ? CallStatus.Eof
                        : CallStatus.Success,
                    batch?.Count ?? 0);

                return batch;
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Read, CallStatus.Failure);

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Cleanup, _demand, null, 0, ref id);
            Exception? failure = null;

            try
            {
                await _inner.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

            if (_control?.ClaimCleanupFailure() is { } marker)
            {
                failure = GraphReadCleanup.Combine(failure, marker);
            }

            _recorder.Finish(
                call,
                _source,
                CallStage.Cleanup,
                failure is null
                    ? CallStatus.Success
                    : CallStatus.Failure);

            GraphReadCleanup.Throw(failure);
        }
    }

    private sealed class RecordingDurations : IGraphDurationContributionSource
    {
        private readonly IGraphDurationContributionSource _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        public RecordingDurations(
            IGraphDurationContributionSource inner,
            Recorder recorder,
            Address source
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
        }

        public async ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            long cursor = 0;
            var call = _recorder.Begin(_source, CallStage.Open, demand, null, 0, ref cursor);

            try
            {
                var opened = await _inner.OpenAsync(demand, execution, cancellationToken);
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Success);

                return new DurationCursor(opened, _recorder, _source, demand, cursor);
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }

    private sealed class DurationCursor : IGraphDurationContributionCursor
    {
        private readonly long _cursor;
        private readonly GraphTickRange _demand;
        private readonly IGraphDurationContributionCursor _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;

        public DurationCursor(
            IGraphDurationContributionCursor inner,
            Recorder recorder,
            Address source,
            GraphTickRange demand,
            long cursor
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _demand = demand;
            _cursor = cursor;
        }

        public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

        public async ValueTask<GraphDurationContributionBatch?> ReadAsync(
            int maximumContributions,
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, _demand, null, maximumContributions, ref id);

            try
            {
                _recorder.Delegating(call, maximumContributions);
                var batch = await _inner.ReadAsync(maximumContributions, cancellationToken);
                _recorder.Finish(
                    call,
                    _source,
                    CallStage.Read,
                    batch is null
                        ? CallStatus.Eof
                        : CallStatus.Success,
                    batch?.Count ?? 0);

                return batch;
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Read, CallStatus.Failure);

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Cleanup, _demand, null, 0, ref id);
            Exception? failure = null;

            try
            {
                await _inner.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

            _recorder.Finish(
                call,
                _source,
                CallStage.Cleanup,
                failure is null
                    ? CallStatus.Success
                    : CallStatus.Failure);

            GraphReadCleanup.Throw(failure);
        }
    }
}
