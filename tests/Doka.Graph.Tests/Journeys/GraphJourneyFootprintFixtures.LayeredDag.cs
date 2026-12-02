namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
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
}
