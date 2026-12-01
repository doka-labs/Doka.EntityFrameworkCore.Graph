namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    private static readonly string[] s_successfulJourneyScenarios =
    [
        "ties", "waiting", "revisit", "affine", "nonfifo", "throughout", "override", "transfer",
        "heterogeneous-unavailable", "heterogeneous-filtered",
    ];

    /// <summary>Gets every positive fixture whose independent public terminals were previously combined.</summary>
    public static TheoryData<string, string> SuccessfulJourneyCases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Keep selected targets ordered while each successful fixture becomes an isolated test case.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var scenario in s_successfulJourneyScenarios)
                {
                    cases.Add(targets[index].Alias, scenario);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independently selected witness and fastest-result terminal cases.</summary>
    public static TheoryData<string, string, GraphJourneyObjective> ResultTerminalCases => TerminalCases(
        [GraphJourneyObjective.Any, GraphJourneyObjective.Fastest]);

    /// <summary>Gets independently selected exploration terminal cases.</summary>
    public static TheoryData<string, string, GraphJourneyObjective> ExplorationTerminalCases => TerminalCases(
    [
        GraphJourneyObjective.Existence, GraphJourneyObjective.Any,
        GraphJourneyObjective.EarliestArrival, GraphJourneyObjective.Fastest,
    ]);

    /// <summary>Gets each independent waiting, first-departure and availability boundary.</summary>
    public static TheoryData<string, string, string, bool> JourneyBoundaryCases
    {
        get
        {
            (string Scenario, string Variant, bool Expected)[] boundaries =
            [
                ("waiting", "exact-budget", true),
                ("waiting", "early-arrival", false),
                ("waiting", "short-stay", false),
                ("waiting", "short-total", false),
                ("waiting", "forbidden", false),
                ("affine", "exact-start", false),
                ("affine", "before-profile", false),
                ("affine", "first-profile", true),
                ("override", "throughout", true),
                ("throughout", "throughout", false),
            ];

            var cases = new TheoryData<string, string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Each boundary is independently observable and must run with its own fixture state.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var boundary in boundaries)
                {
                    cases.Add(targets[index].Alias, boundary.Scenario, boundary.Variant, boundary.Expected);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets the independent shared-duration and first-departure optimum boundaries.</summary>
    public static TheoryData<string, string, long> JourneyResultBoundaryCases
    {
        get
        {
            var cases = new TheoryData<string, string, long>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected server ordering for the two independent timed-result controls.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "ties", 0);
                cases.Add(targets[index].Alias, "nonfifo", 100);
            }

            return cases;
        }
    }

    /// <summary>Builds independently selected positive terminal cases over the original fixture domain.</summary>
    private static TheoryData<string, string, GraphJourneyObjective> TerminalCases(
        ReadOnlySpan<GraphJourneyObjective> objectives
    )
    {
        var cases = new TheoryData<string, string, GraphJourneyObjective>();
        var targets = MariaDbTarget.Selected();

        // WHY: Keep target and scenario ordering while every terminal owns an independent database case.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            foreach (var scenario in s_successfulJourneyScenarios)
            {
                foreach (var objective in objectives)
                {
                    cases.Add(targets[index].Alias, scenario, objective);
                }
            }
        }

        return cases;
    }

    /// <summary>Selects the same mapped direct or profile duration role used by the original fixture.</summary>
    private static GraphDurations JourneyDurations(
        string scenario
    ) => scenario is "affine"
        or "nonfifo"
        or "fifo-required"
        or "missing-unavailable"
        or "missing-available"
        or "conflict-unavailable"
        or "conflict-available"
        ? s_profile
        : s_direct;

    /// <summary>Builds the unchanged ordinary journey description for one native temporal fixture.</summary>
    private static GraphJourneyQuery<long, int, int> CreateJourneyQuery(
        NativeContext context,
        string scenario
    ) => CreateJourneyQuery(
        context
            .Graph<JourneyGraph>()
            .InGraph(7),
        scenario);

    /// <summary>Builds the ordinary description on the actual scope reused by related terminal calls.</summary>
    private static GraphJourneyQuery<long, int, int> CreateJourneyQuery(
        GraphScope<long, int, int> scope,
        string scenario
    )
    {
        var waiting = scenario is "waiting" or "transfer" or "maximum-stay"
            ? JourneyWaiting.Allow(null, null)
            : JourneyWaiting.Forbidden;

        var query = scope
            .JourneysBetween(1, 3, JourneyDurations(scenario), GraphEdgeAvailabilityRule.AtDeparture, waiting)
            .DepartAt(s_epoch)
            .ArrivalNoLaterThan(At(200));

        return scenario is "affine" or "nonfifo" or "fifo-required"
            ? query
                .DepartNoEarlierThan(s_epoch)
                .FirstDepartureNoLaterThan(At(20))
            : query;
    }

    /// <summary>Applies one independently selected boundary to the unchanged fixture query.</summary>
    private static GraphJourneyQuery<long, int, int> JourneyBoundaryQuery(
        NativeContext context,
        string scenario,
        string variant
    )
    {
        if (scenario is "waiting")
        {
            var waiting = variant switch
            {
                "exact-budget" or "early-arrival" => JourneyWaiting.Allow(
                    TimeSpan.FromTicks(20),
                    TimeSpan.FromTicks(20)),
                "short-stay" => JourneyWaiting.Allow(TimeSpan.FromTicks(19), null),
                "short-total" => JourneyWaiting.Allow(null, TimeSpan.FromTicks(19)),
                "forbidden" => JourneyWaiting.Forbidden,
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            };

            var query = context
                .Graph<JourneyGraph>()
                .InGraph(7)
                .JourneysBetween(1, 3, JourneyDurations(scenario), GraphEdgeAvailabilityRule.AtDeparture, waiting)
                .DepartAt(s_epoch);

            return variant switch
            {
                "exact-budget" => query.ArrivalNoLaterThan(At(20)),
                "early-arrival" => query.ArrivalNoLaterThan(At(19)),
                _ => query,
            };
        }

        var configured = CreateJourneyQuery(context, scenario);

        return scenario is "affine"
            ? variant switch
            {
                "exact-start" => configured.DepartAt(s_epoch),
                "before-profile" => configured.FirstDepartureNoLaterThan(At(9)),
                "first-profile" => configured.FirstDepartureNoLaterThan(At(10)),
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            }
            : configured.EdgeAvailability(GraphEdgeAvailabilityRule.Throughout);
    }

    /// <summary>Returns the literal independent earliest-arrival oracle used by the original test.</summary>
    private static (long Arrival, long Departure, int[] Edges) ExpectedJourney(
        string scenario
    ) => scenario switch
    {
        "ties" => (20L, 0L, [3]),
        "waiting" => (20L, 0L, [1, 2]),
        "revisit" => (20L, 0L, [1, 2, 3]),
        "affine" => (30L, 10L, [1, 2]),
        "nonfifo" => (10L, 10L, [1]),
        "throughout" or "override" => (20L, 0L, [1]),
        "transfer" => (30L, 0L, [1, 2]),
        "heterogeneous-unavailable" or "heterogeneous-filtered" => (10L, 0L, [1]),
        _ => throw new InvalidOperationException("Unknown independent journey fixture."),
    };

    /// <summary>Asserts the shared post-execution resource and host-transaction contract.</summary>
    private static void AssertJourneyReadReleased(
        NativeDatabase database,
        NativeContext context,
        IDbContextTransaction transaction
    )
    {
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
