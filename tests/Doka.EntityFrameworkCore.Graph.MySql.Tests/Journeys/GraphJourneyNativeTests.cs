namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks independent timed witnesses through public queries over actual native feature rows.</summary>
public sealed partial class GraphJourneyNativeTests
{
    private static readonly DateTime s_epoch = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_direct = new("travel");
    private static readonly GraphDurations s_profile = new("profile");
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphJourneyNativeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets native targets and independently specified temporal fixtures.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ties",
                        "waiting",
                        "revisit",
                        "affine",
                        "nonfifo",
                        "fifo-required",
                        "missing-unavailable",
                        "missing-available",
                        "throughout",
                        "override",
                        "transfer",
                        "maximum-stay",
                        "negative-unavailable",
                        "negative-available",
                        "heterogeneous-unavailable",
                        "heterogeneous-filtered",
                        "heterogeneous-applicable",
                        "conflict-unavailable",
                        "conflict-available",
                    })
                {
                    result.Add(target.Alias, scenario);
                }
            }

            return result;
        }
    }

    /// <summary>Gets every explicitly selected native server target.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Compares actual public/native execution with fixed independently calculated journeys.</summary>
    /// <param name="target">The actual server target.</param>
    /// <param name="scenario">The temporal fixture.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task PublicJourneysPreserveExactTemporalSemantics(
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

        var durations = scenario is "affine"
            or "nonfifo"
            or "fifo-required"
            or "missing-unavailable"
            or "missing-available"
            or "conflict-unavailable"
            or "conflict-available"
            ? s_profile
            : s_direct;

        var waiting = scenario is "waiting" or "transfer" or "maximum-stay"
            ? JourneyWaiting.Allow(null, null)
            : JourneyWaiting.Forbidden;

        var query = scope
            .JourneysBetween(1, 3, durations, GraphEdgeAvailabilityRule.AtDeparture, waiting)
            .DepartAt(s_epoch)
            .ArrivalNoLaterThan(At(200));

        if (scenario is "affine" or "nonfifo" or "fifo-required")
        {
            query = query
                .DepartNoEarlierThan(s_epoch)
                .FirstDepartureNoLaterThan(At(20));
        }

        using var observation = database.Probe.Observe();
        var support = query.InspectSupport(GraphJourneyObjective.EarliestArrival);
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Empty(database.Probe.Commands);

        // Act
        if (scenario is "fifo-required"
            or "missing-available"
            or "negative-available"
            or "heterogeneous-applicable"
            or "conflict-available")
        {
            var error = await Assert.ThrowsAsync<GraphDurationException>(() =>
                query.EarliestArrivalAsync(cancellationToken));

            // Assert
            Assert.Equal(
                scenario switch
                {
                    "fifo-required" => GraphDurationFailureReason.NonFifo,
                    "negative-available" => GraphDurationFailureReason.NegativeDuration,
                    "conflict-available" => GraphDurationFailureReason.ConflictingSections,
                    _ => GraphDurationFailureReason.MissingDuration,
                },
                error.DurationReason);
        }
        else if (scenario is "missing-unavailable"
            or "negative-unavailable"
            or "maximum-stay"
            or "conflict-unavailable")
        {
            Assert.False(await query.ExistsAsync(cancellationToken));
        }
        else
        {
            var result = await query.EarliestArrivalAsync(cancellationToken);
            var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
            (long Arrival, long Departure, int[] Edges) expected = scenario switch
            {
                "ties" => (20L, 0L, new[] { 3 }),
                "waiting" => (20L, 0L, new[] { 1, 2 }),
                "revisit" => (20L, 0L, new[] { 1, 2, 3 }),
                "affine" => (30L, 10L, new[] { 1, 2 }),
                "nonfifo" => (10L, 10L, new[] { 1 }),
                "throughout" or "override" => (20L, 0L, new[] { 1 }),
                "transfer" => (30L, 0L, new[] { 1, 2 }),
                "heterogeneous-unavailable" or "heterogeneous-filtered" => (10L, 0L, new[] { 1 }),
                _ => throw new InvalidOperationException("Unknown independent journey fixture."),
            };

            // Assert
            Assert.True(result.IsOptimal);
            Assert.Equal(At(expected.Arrival), journey.ArrivalUtc);
            Assert.Equal(At(expected.Departure), journey.FirstDepartureUtc);
            Assert.Equal(expected.Edges, journey.Select(step => step.Edge.Key));
            Assert.Equal(
                scenario switch
                {
                    "waiting" => 20,
                    "transfer" => 10,
                    _ => 0,
                },
                journey.TotalWaiting.Ticks);

            Assert.True(await query.ExistsAsync(cancellationToken));
            Assert.True((await query.FindAsync(cancellationToken)).Exists);
            var fastest = await query.FastestAsync(cancellationToken);
            Assert.True(fastest.IsOptimal);
            Assert.Equal(
                scenario is "nonfifo"
                    ? 0
                    : expected.Arrival - expected.Departure,
                fastest.Journey!.Duration.Ticks);

            Assert.True((await query.ExploreExistsAsync(cancellationToken)).IsComplete);
            Assert.True((await query.ExploreFindAsync(cancellationToken)).IsComplete);
            Assert.True((await query.ExploreEarliestArrivalAsync(cancellationToken)).IsComplete);
            Assert.True((await query.ExploreFastestAsync(cancellationToken)).IsComplete);

            if (scenario is "waiting")
            {
                var bounded = scope
                    .JourneysBetween(
                        1,
                        3,
                        durations,
                        GraphEdgeAvailabilityRule.AtDeparture,
                        JourneyWaiting.Allow(TimeSpan.FromTicks(20), TimeSpan.FromTicks(20)))
                    .DepartAt(s_epoch);

                Assert.True(
                    await bounded
                        .ArrivalNoLaterThan(At(20))
                        .ExistsAsync(cancellationToken));

                Assert.False(
                    await bounded
                        .ArrivalNoLaterThan(At(19))
                        .ExistsAsync(cancellationToken));

                Assert.False(
                    await scope
                        .JourneysBetween(
                            1,
                            3,
                            durations,
                            GraphEdgeAvailabilityRule.AtDeparture,
                            JourneyWaiting.Allow(TimeSpan.FromTicks(19), null))
                        .DepartAt(s_epoch)
                        .ExistsAsync(cancellationToken));

                Assert.False(
                    await scope
                        .JourneysBetween(
                            1,
                            3,
                            durations,
                            GraphEdgeAvailabilityRule.AtDeparture,
                            JourneyWaiting.Allow(null, TimeSpan.FromTicks(19)))
                        .DepartAt(s_epoch)
                        .ExistsAsync(cancellationToken));

                Assert.False(
                    await scope
                        .JourneysBetween(
                            1,
                            3,
                            durations,
                            GraphEdgeAvailabilityRule.AtDeparture,
                            JourneyWaiting.Forbidden)
                        .DepartAt(s_epoch)
                        .ExistsAsync(cancellationToken));
            }

            if (scenario is "affine")
            {
                Assert.False(
                    await query
                        .DepartAt(s_epoch)
                        .ExistsAsync(cancellationToken));

                Assert.False(
                    await query
                        .FirstDepartureNoLaterThan(At(9))
                        .ExistsAsync(cancellationToken));

                Assert.True(
                    await query
                        .FirstDepartureNoLaterThan(At(10))
                        .ExistsAsync(cancellationToken));
            }

            if (scenario is "ties")
            {
                var shared = await scope
                    .JourneysBetween(
                        1,
                        3,
                        new GraphDurations("shared"),
                        GraphEdgeAvailabilityRule.AtDeparture,
                        JourneyWaiting.Forbidden)
                    .DepartAt(s_epoch)
                    .EarliestArrivalAsync(cancellationToken);

                Assert.NotNull(shared.Journey);
                Assert.Single(shared.Journey);
                Assert.Equal(s_epoch, shared.Journey.ArrivalUtc);
            }

            if (scenario is "nonfifo")
            {
                var exactFirst = await query
                    .FirstDepartureNoLaterThan(s_epoch)
                    .EarliestArrivalAsync(cancellationToken);

                Assert.Equal(At(100), exactFirst.Journey!.ArrivalUtc);
            }

            if (scenario is "override")
            {
                Assert.True(
                    await query
                        .EdgeAvailability(GraphEdgeAvailabilityRule.Throughout)
                        .ExistsAsync(cancellationToken));
            }

            if (scenario is "throughout")
            {
                Assert.False(
                    await query
                        .EdgeAvailability(GraphEdgeAvailabilityRule.Throughout)
                        .ExistsAsync(cancellationToken));
            }

            var zero = await scope
                .JourneysBetween(
                    1,
                    1,
                    durations,
                    GraphEdgeAvailabilityRule.Throughout,
                    JourneyWaiting.Forbidden)
                .DepartAt(s_epoch)
                .FirstDepartureNoLaterThan(At(-10))
                .FindAsync(cancellationToken);

            Assert.NotNull(zero.Journey);
            Assert.Empty(zero.Journey);
            Assert.Null(zero.Journey.FirstDepartureUtc);
            Assert.Equal(s_epoch, zero.Journey.ArrivalUtc);
            Assert.Equal(TimeSpan.Zero, zero.Journey.Duration);
            Assert.Equal(expected.Edges, journey.Select(step => step.Edge.Key));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks actual-owner budget stops, cancellation and borrowed-rental lifetime.</summary>
    /// <param name="target">The actual native target.</param>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task JourneyBudgetsCancellationAndLifetimeUseTheActualOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "ties"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "ties", cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 });

        var query = scope
            .JourneysBetween(
                1,
                3,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch);

        // Act
        var exploration = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exact = await Assert.ThrowsAsync<GraphBudgetExceededException>(() =>
            query.EarliestArrivalAsync(cancellationToken));

        var transitionScope = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var zero = await transitionScope
            .JourneysBetween(
                1,
                1,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FindAsync(cancellationToken);

        var transition = await transitionScope
            .JourneysBetween(
                1,
                3,
                s_direct,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .ExploreFastestAsync(cancellationToken);

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            query.ExistsAsync(canceled.Token));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        await context.DisposeAsync();

        // Assert
        Assert.True(zero.Exists);
        Assert.Empty(zero.Journey!);
        Assert.Equal(GraphStopReason.TransitionLimit, transition.StopReason);
        Assert.False(exploration.IsComplete);
        Assert.Equal(GraphStopReason.RetainedStateLimit, exploration.StopReason);
        Assert.Null(exploration.Result);
        Assert.Equal(GraphStopReason.RetainedStateLimit, exact.StopReason);
        Assert.Equal(canceled.Token, cancellation.CancellationToken);
        Assert.Throws<ObjectDisposedException>(() => query.InspectSupport(GraphJourneyObjective.Any));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Cancels after a genuine profile reader opens and verifies native cleanup and host reuse.</summary>
    /// <param name="target">The actual native target.</param>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task NativeProfileCancellationPreservesTokenAndReleasesTheReader(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "affine"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "affine", cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new ProfileCancellation(operation);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .JourneysBetween(1, 3, s_profile, GraphEdgeAvailabilityRule.AtDeparture, JourneyWaiting.Forbidden)
            .DepartNoEarlierThan(s_epoch)
            .ArrivalNoLaterThan(At(200));

        using var observation = database.Probe.Observe();

        // Act
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            query.EarliestArrivalAsync(operation.Token));

        var count = await context
            .Set<JourneyNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.NotNull(interceptor.Reader);
        Assert.True(interceptor.Reader.IsClosed);
        Assert.Equal(operation.Token, error.CancellationToken);
        Assert.Equal(4, count);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model,
        string scenario
    )
    {
        model
            .Entity<JourneyInstance>()
            .ToTable("JourneyInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<JourneyInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<JourneyNode>()
            .ToTable("JourneyNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<JourneyEdge>()
            .ToTable("JourneyEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<JourneyEdge>()
            .Property(row => row.Rule)
            .HasConversion<int>();

        model
            .Entity<JourneySection>()
            .ToTable("JourneySections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<JourneySection>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (scenario.StartsWith("heterogeneous-", StringComparison.Ordinal))
        {
            model
                .Entity<JourneyOtherEdge>()
                .ToTable("JourneyOtherEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });
        }

        model
            .Entity<JourneySection>()
            .Property(row => row.Base)
            .HasConversion(
                new ValueConverter<TimeSpan, long>(value => value.Ticks, value => TimeSpan.FromTicks(value)));

        model.HasGraph<JourneyGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<JourneyInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<JourneyNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End))
                .TransferRules(
                    row => TimeSpan.FromTicks(row.TransferTicks),
                    row => row.MaximumTicks.HasValue
                        ? TimeSpan.FromTicks(row.MaximumTicks.Value)
                        : null));

            graph.Edges<JourneyEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End))
                    .Durations(s_direct, duration => duration.Read(row => TimeSpan.FromTicks(row.DurationTicks)))
                    .Durations(new GraphDurations("shared"), duration => duration.Constant(TimeSpan.Zero))
                    .Durations(
                        s_profile,
                        duration =>
                        {
                            duration.Segments<JourneySection>(section => section
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.Base)
                                .HasLinearOrigin(row => row.Origin)
                                .HasLinearRate(row => row.Change, row => row.Elapsed));

                            if (scenario is "fifo-required")
                            {
                                duration.RequireFifo();
                            }
                        });

                if (scenario is "override")
                {
                    source.JourneyAvailabilityRule(row => row.Rule);
                }
            });

            if (scenario.StartsWith("heterogeneous-", StringComparison.Ordinal))
            {
                graph.Edges<JourneyOtherEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled)
                    .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End)));
            }
        });
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        string scenario,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `JourneyInstances` (`Id`) VALUES (7)",
            cancellationToken);

        for (var id = 1; id <= 4; id++)
        {
            var transfer = scenario is "transfer" or "maximum-stay" && id == 2
                ? 10
                : 0;

            long? maximum = scenario is "maximum-stay" && id == 2
                ? 9
                : null;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `JourneyNodes` (`GraphId`, `Id`, `Start`, `End`, `TransferTicks`, `MaximumTicks`)
                VALUES (7, {id}, {s_epoch}, {At(200)}, {transfer}, {maximum})
                """,
                cancellationToken);
        }

        var edges = scenario switch
        {
            "ties" => new[] { Edge(1, 1, 2, 10), Edge(2, 2, 3, 10), Edge(3, 1, 3, 20) },
            "waiting" => new[] { Edge(1, 1, 2, 0), Edge(2, 2, 3, 0, 20, 30) },
            "revisit" => new[] { Edge(1, 1, 2, 10), Edge(2, 2, 1, 10), Edge(3, 1, 3, 0, 20, 30) },
            "affine" => new[] { Edge(1, 1, 2, 0, 0, 30), Edge(2, 2, 3, 0, 30, 40) },
            "nonfifo" or "fifo-required" => new[] { Edge(1, 1, 3, 0, 0, 20) },
            "missing-unavailable" => new[] { Edge(1, 1, 3, 0, 100, 110) },
            "missing-available" => new[] { Edge(1, 1, 3, 0) },
            "negative-unavailable" => new[] { Edge(1, 1, 3, -1, 100, 110) },
            "negative-available" => new[] { Edge(1, 1, 3, -1) },
            "conflict-unavailable" => new[] { Edge(1, 1, 3, 0, 100, 110) },
            "conflict-available" => new[] { Edge(1, 1, 3, 0, 0, 20) },
            "heterogeneous-unavailable" or "heterogeneous-filtered" => new[] { Edge(1, 1, 3, 10) },
            "heterogeneous-applicable" => new[] { Edge(1, 1, 2, 10) },
            "throughout" or "override" => new[] { Edge(1, 1, 3, 20, 0, 10) },
            "transfer" or "maximum-stay" => new[] { Edge(1, 1, 2, 10), Edge(2, 2, 3, 10) },
            _ => throw new InvalidOperationException("Unknown journey seed."),
        };

        foreach (var edge in edges)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `JourneyEdges` (`GraphId`, `Id`, `From`, `To`, `Start`, `End`, `DurationTicks`, `Rule`)
                VALUES ({edge.GraphId}, {edge.Id}, {edge.From}, {edge.To}, {edge.Start}, {edge.End},
                    {edge.DurationTicks}, {(int)edge.Rule})
                """,
                cancellationToken);
        }

        if (scenario.StartsWith("heterogeneous-", StringComparison.Ordinal))
        {
            var from = scenario is "heterogeneous-applicable"
                ? 2
                : 1;

            var start = scenario is "heterogeneous-unavailable"
                ? At(100)
                : s_epoch;

            var enabled = scenario is not "heterogeneous-filtered";
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `JourneyOtherEdges` (`GraphId`, `Id`, `From`, `To`, `Start`, `End`, `Enabled`)
                VALUES (7, 2, {from}, 3, {start}, {At(200)}, {enabled})
                """,
                cancellationToken);
        }

        var sections = new List<JourneySection>();

        if (scenario is "affine")
        {
            sections.AddRange([Section(1, 1, 0, 30, 10, linear: true), Section(2, 2, 30, 40, 0)]);
        }

        if (scenario is "nonfifo" or "fifo-required")
        {
            sections.AddRange([Section(1, 1, 0, 10, 100), Section(2, 1, 10, 20, 0)]);
        }

        if (scenario is "conflict-unavailable" or "conflict-available")
        {
            sections.AddRange([Section(1, 1, 0, 20, 10), Section(2, 1, 0, 20, 20)]);
        }

        // WHY: Persist the prepared section list in fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sectionIndex = 0; sectionIndex < sections.Count; sectionIndex++)
        {
            var section = sections[sectionIndex];
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `JourneySections` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `Kind`, `Base`,
                    `Origin`, `Change`, `Elapsed`)
                VALUES ({section.Id}, {section.GraphId}, {section.Edge}, {section.Start}, {section.End},
                    {(int)section.Kind}, {section.Base.Ticks}, {section.Origin}, {section.Change}, {section.Elapsed})
                """,
                cancellationToken);
        }
    }

    private static DateTime At(
        long ticks
    ) => s_epoch.AddTicks(ticks);

    private static JourneyEdge Edge(
        int id,
        int from,
        int to,
        long ticks,
        long start = 0,
        long end = 200
    ) => new()
    {
        GraphId = 7,
        Id = id,
        From = from,
        To = to,
        DurationTicks = ticks,
        Start = At(start),
        End = At(end),
        Rule = GraphEdgeAvailabilityRule.AtDeparture,
    };

    private static JourneySection Section(
        int id,
        int edge,
        long start,
        long end,
        long ticks,
        bool linear = false
    ) => new()
    {
        Id = id,
        GraphId = 7,
        Edge = edge,
        Start = At(start),
        End = At(end),
        Base = TimeSpan.FromTicks(ticks),
        Kind = linear
            ? GraphDurationSectionKind.Linear
            : GraphDurationSectionKind.Constant,
        Origin = s_epoch,
        Change = linear
            ? 1
            : 0,
        Elapsed = 1,
    };

    private sealed class ProfileCancellation : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _operation;

        public ProfileCancellation(
            CancellationTokenSource operation
        )
        {
            _operation = operation;
        }

        internal DbDataReader? Reader { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken
        )
        {
            if (Reader is null
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`JourneySections`", StringComparison.Ordinal))
            {
                Reader = result;
                _operation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Uses public complete keys for the native journey consumer.</summary>
    public sealed class JourneyGraph : GraphAccess<long, int, int> { }

    private sealed class JourneyInstance
    {
        public long Id { get; set; }
    }

    private sealed class JourneyNode
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public long TransferTicks { get; set; }
        public long? MaximumTicks { get; set; }
    }

    private sealed class JourneyEdge
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public int From { get; set; }
        public int To { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public long DurationTicks { get; set; }
        public GraphEdgeAvailabilityRule Rule { get; set; }
    }

    private sealed class JourneyOtherEdge
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public int From { get; set; }
        public int To { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public bool Enabled { get; set; }
    }

    private sealed class JourneySection
    {
        public int Id { get; set; }
        public long GraphId { get; set; }
        public int Edge { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Base { get; set; }
        public DateTime Origin { get; set; }
        public long Change { get; set; }
        public long Elapsed { get; set; }
    }
}
