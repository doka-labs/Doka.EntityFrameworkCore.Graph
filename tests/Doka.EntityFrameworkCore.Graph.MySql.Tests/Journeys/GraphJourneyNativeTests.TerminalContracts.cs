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

    /// <summary>Inspects each declared journey fixture without dispatching native work.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InspectSupport_PublicJourney_SupportInspectionDoesNotDispatchNativeCommands(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport(GraphJourneyObjective.EarliestArrival);

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Empty(database.Probe.Commands);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Proves positive temporal existence independently of witness and optimum terminals.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task ExistsAsync_PublicJourneyExistence_PreservesItsPositiveFixture(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var exists = await query.ExistsAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Executes one independently selected witness or fastest terminal.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="objective">The independently selected public terminal objective.</param>
    [Theory]
    [MemberData(nameof(ResultTerminalCases))]
    public async Task FindAsync_PublicJourneyResultTerminals_PreserveTheirDeclaredObjective(
        string target,
        string scenario,
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var result = objective switch
        {
            GraphJourneyObjective.Any => await query.FindAsync(cancellationToken),
            GraphJourneyObjective.Fastest => await query.FastestAsync(cancellationToken),

            // WHY: This route-bearing contract excludes the existence and arrival-only terminal forms.
            GraphJourneyObjective.Existence or GraphJourneyObjective.EarliestArrival
                => throw new ArgumentOutOfRangeException(nameof(objective)),
            _ => throw new ArgumentOutOfRangeException(nameof(objective)),
        };

        // Assert
        Assert.True(result.Exists);

        if (objective is GraphJourneyObjective.Fastest)
        {
            var expected = ExpectedJourney(scenario);
            Assert.True(result.IsOptimal);
            var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
            Assert.Equal(
                scenario is "nonfifo"
                    ? 0
                    : expected.Arrival - expected.Departure,
                journey.Duration.Ticks);
        }

        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Completes one independently selected exploration terminal on a positive fixture.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="objective">The independently selected public terminal objective.</param>
    [Theory]
    [MemberData(nameof(ExplorationTerminalCases))]
    public async Task ExploreExistsAsync_PublicJourneyExplorationTerminals_CompleteTheirPositiveFixture(
        string target,
        string scenario,
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var result = objective switch
        {
            GraphJourneyObjective.Existence => await query.ExploreExistsAsync(cancellationToken),
            GraphJourneyObjective.Any => await query.ExploreFindAsync(cancellationToken),
            GraphJourneyObjective.EarliestArrival => await query.ExploreEarliestArrivalAsync(cancellationToken),
            GraphJourneyObjective.Fastest => await query.ExploreFastestAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(objective)),
        };

        // Assert
        Assert.True(result.IsComplete);
        Assert.NotNull(result.Result);
        Assert.True(result.Result.Exists);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Returns the complete zero-edge witness independently of each fixture's edge rules.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task FindAsync_PublicJourneyAlreadyAtTarget_HasNoDepartureOrElapsedDuration(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .JourneysBetween(
                1,
                1,
                JourneyDurations(scenario),
                GraphEdgeAvailabilityRule.Throughout,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FirstDepartureNoLaterThan(At(-10));

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.FindAsync(cancellationToken);

        // Assert
        var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
        Assert.Empty(journey);
        Assert.Null(journey.FirstDepartureUtc);
        Assert.Equal(s_epoch, journey.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, journey.Duration);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Checks one independently chosen waiting, departure, or availability boundary.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="variant">The independently selected boundary condition.</param>
    /// <param name="expected">The literal expected existence proof.</param>
    [Theory]
    [MemberData(nameof(JourneyBoundaryCases))]
    public async Task ExistsAsync_PublicJourneyBoundaries_KeepTheirIndependentInclusiveMeaning(
        string target,
        string scenario,
        string variant,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = JourneyBoundaryQuery(context, scenario, variant);
        using var observation = database.Probe.Observe();

        // Act
        var exists = await query.ExistsAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, exists);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Checks the independently selected shared-duration or constrained-first-departure result.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="expectedArrival">The literal expected arrival offset in ticks.</param>
    [Theory]
    [MemberData(nameof(JourneyResultBoundaryCases))]
    public async Task EarliestArrivalAsync_PublicJourneyResultBoundaries_KeepTheirExactArrival(
        string target,
        string scenario,
        long expectedArrival
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = scenario is "ties"
            ? context
                .Graph<JourneyGraph>()
                .InGraph(7)
                .JourneysBetween(
                    1,
                    3,
                    new GraphDurations("shared"),
                    GraphEdgeAvailabilityRule.AtDeparture,
                    JourneyWaiting.Forbidden)
                .DepartAt(s_epoch)
            : CreateJourneyQuery(context, scenario)
                .FirstDepartureNoLaterThan(s_epoch);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.EarliestArrivalAsync(cancellationToken);

        // Assert
        var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
        Assert.Equal(At(expectedArrival), journey.ArrivalUtc);

        if (scenario is "ties")
        {
            Assert.Single(journey);
        }

        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Later terminal calls cannot invalidate the first owned witness of a reused description.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The positive native fixture reused across terminal shapes.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task EarliestArrivalAsync_ReusedJourneyDescription_PreservesItsAlreadyOwnedWitness(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<JourneyGraph>()
            .InGraph(7);

        var query = CreateJourneyQuery(scope, scenario);
        var zeroQuery = scope
            .JourneysBetween(
                1,
                1,
                JourneyDurations(scenario),
                GraphEdgeAvailabilityRule.Throughout,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FirstDepartureNoLaterThan(At(-10));

        var expected = ExpectedJourney(scenario);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Sequential terminal calls are the subject here: they must not invalidate the first owned result.
        var first = await query.EarliestArrivalAsync(cancellationToken);
        var exists = await query.ExistsAsync(cancellationToken);
        var found = await query.FindAsync(cancellationToken);
        var fastest = await query.FastestAsync(cancellationToken);
        var exploredExists = await query.ExploreExistsAsync(cancellationToken);
        var exploredFind = await query.ExploreFindAsync(cancellationToken);
        var exploredEarliest = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exploredFastest = await query.ExploreFastestAsync(cancellationToken);
        var zero = await zeroQuery.FindAsync(cancellationToken);

        // Assert
        var zeroJourney = Assert.IsType<GraphJourney<long, int, int>>(zero.Journey);
        Assert.Empty(zeroJourney);
        Assert.Null(zeroJourney.FirstDepartureUtc);
        Assert.Equal(s_epoch, zeroJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, zeroJourney.Duration);

        var journey = Assert.IsType<GraphJourney<long, int, int>>(first.Journey);
        Assert.True(first.IsOptimal);
        Assert.Equal(At(expected.Arrival), journey.ArrivalUtc);
        Assert.Equal(At(expected.Departure), journey.FirstDepartureUtc);
        Assert.Equal(expected.Edges, journey.Select(step => step.Edge.Key));
        Assert.True(exists);
        Assert.True(found.Exists);
        Assert.True(fastest.IsOptimal);
        Assert.Equal(
            scenario is "nonfifo"
                ? 0
                : expected.Arrival - expected.Departure,
            Assert.IsType<GraphJourney<long, int, int>>(fastest.Journey)
                .Duration.Ticks);

        Assert.True(exploredExists.IsComplete);
        Assert.True(exploredFind.IsComplete);
        Assert.True(exploredEarliest.IsComplete);
        Assert.True(exploredFastest.IsComplete);
        AssertJourneyReadReleased(database, context, transaction);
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
