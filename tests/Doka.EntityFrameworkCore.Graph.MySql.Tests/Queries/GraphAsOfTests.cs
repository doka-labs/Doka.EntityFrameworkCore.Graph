namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphAsOfTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<int> s_conversions = new();
    private readonly GraphDatabaseFixture _fixture;

    public GraphAsOfTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_ExplicitView_PreservesTicksAndDistinguishesPopulationFromTraversal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var ordinary = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        var input = DateTime.SpecifyKind(
            s_start
                .AddHours(-2)
                .AddTicks(7),
            DateTimeKind.Unspecified);

        s_conversions.Value = 0;
        var scope = ordinary
            .AsOf(input)
            .WithQueryOptions(new GraphQueryOptions());

        var captured = scope.CaptureReadRequest();
        var blocked = scope
            .WhereTraversalNodes(_ => false)
            .WhereTraversalEdges(_ => false);

        using var observation = database.Probe.Observe();

        // Act
        var nodes = await blocked
            .Nodes
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var edges = await blocked
            .Edges
            .Select(edge => edge.Key)
            .ToListAsync(cancellationToken);

        var contains = await blocked.ContainsNodeAsync(1, cancellationToken);
        var absentAvailability = await scope.ContainsNodeAsync(3, cancellationToken);
        var route = await scope.CanReachAsync(1, 2, cancellationToken);
        var blockedRoute = await blocked.CanReachAsync(1, 2, cancellationToken);
        var unavailableTarget = await scope.CanReachAsync(1, 3, cancellationToken);
        var selfUnavailable = await scope.CanReachAsync(3, 3, cancellationToken);
        var before = await ordinary
            .AsOf(
                s_start
                    .AddHours(1)
                    .AddTicks(-1))
            .CanReachAsync(1, 2, cancellationToken);

        var atEnd = await ordinary
            .AsOf(s_start.AddHours(1))
            .CanReachAsync(1, 2, cancellationToken);

        var reset = scope
            .Structural()
            .CaptureReadRequest();

        // Assert
        Assert.Equal(s_start.AddTicks(7), captured.AsOfUtc);
        Assert.Equal(1, s_conversions.Value);
        Assert.Null(reset.AsOfUtc);
        Assert.True(reset.ExplicitStructural);
        Assert.Equal(new long[] { 1, 2, 4 }, nodes.Order());
        Assert.Equal(new long[] { 101 }, edges);
        Assert.True(contains);
        Assert.False(absentAvailability);
        Assert.True(route);
        Assert.False(blockedRoute);
        Assert.False(unavailableTarget);
        Assert.False(selfUnavailable);
        Assert.True(before);
        Assert.False(atEnd);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_NativePeriodicCalendarAndRuleLocalExceptions_KeepCountsWithoutRefill(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        // Act
        var excludedFirst = await graph
            .AsOf(s_start.AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var second = await graph
            .AsOf(
                s_start
                    .AddDays(1)
                    .AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var noRefill = await graph
            .AsOf(
                s_start
                    .AddDays(2)
                    .AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var calendar = await graph
            .AsOf(s_start.AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarCut = await graph
            .AsOf(
                s_start
                    .AddHours(4)
                    .AddMinutes(20))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarAfterCut = await graph
            .AsOf(
                s_start
                    .AddHours(4)
                    .AddMinutes(30))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarSecond = await graph
            .AsOf(
                s_start
                    .AddDays(1)
                    .AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarNoRefill = await graph
            .AsOf(
                s_start
                    .AddDays(2)
                    .AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var foreignOwner = await graph
            .AsOf(s_start)
            .CanReachAsync(4, 1, cancellationToken);

        // Assert
        Assert.False(excludedFirst);
        Assert.True(second);
        Assert.False(noRefill);
        Assert.True(calendar);
        Assert.False(calendarCut);
        Assert.True(calendarAfterCut);
        Assert.True(calendarSecond);
        Assert.False(calendarNoRefill);
        Assert.False(foreignOwner);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_SetPathAndPageResults_ConsumeTheExactViewAndBindPositionsToIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        var view = graph.AsOf(new DateTimeOffset(s_start));

        // Act
        var reached = await view
            .ReachableFrom(1)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var adjacent = await view
            .OutgoingEdgesOf(1)
            .Select(edge => edge.Key)
            .ToListAsync(cancellationToken);

        var path = await view
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        var missingPath = await view
            .PathsBetween(1, 3)
            .ShortestAsync(cancellationToken);

        var page = await view
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        var exported = page.After!.Export();
        var nextView = graph
            .AsOf(s_start.AddTicks(1))
            .Nodes
            .Select(node => node.Key);

        var mismatch = Record.Exception(() => nextView.ImportPosition(exported));

        // Assert
        Assert.Equal(new long[] { 2 }, reached);
        Assert.Equal(new long[] { 101 }, adjacent);
        Assert.Equal(GraphPathOutcome.Found, path.Outcome);
        Assert.Equal(GraphPathOutcome.NoRoute, missingPath.Outcome);
        Assert.Equal(3, page.TotalCount);
        Assert.NotNull(mismatch);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Qualifies the actual temporal owner's complete native node and edge lookup indexes.</summary>
    /// <param name="target">The selected native database target.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task InitializeAsync_TemporalAdmissionIndexesIts_CompleteConsumedNodeAndEdgeCoordinates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .AsOf(new DateTimeOffset(s_start))
            .CaptureReadRequest();

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 10000 }, cancellationToken);

        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        using var observation = database.Probe.Observe();

        // Act
        await source.InitializeAsync(execution, cancellationToken);
        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Direct`", StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        List<List<Dictionary<string, object?>>> catalogs = [];
        List<List<Dictionary<string, object?>>> plans = [];

        for (var index = 0; index < creates.Length; index++)
        {
            var address = Regex
                .Match(
                    creates[index],
                    "^CREATE TEMPORARY TABLE (`[^`]+`)",
                    RegexOptions.CultureInvariant)
                .Groups[1].Value;

            var coordinate = index == 0
                ? "K0"
                : "E0";

            catalogs.Add(
                await GraphSetLookupTests.RowsAsync(
                    context,
                    $$"""
                    SHOW INDEX
                    FROM {{address}}
                    """,
                    [],
                    cancellationToken));

            plans.Add(
                await GraphSetLookupTests.RowsAsync(
                    context,
                    $$"""
                    {{MySqlExplainFacts.TraditionalPrefix(context)}}SELECT `Sequence`
                    FROM {{address}}
                    WHERE `{{coordinate}}` = 1
                    """,
                    [],
                    cancellationToken));
        }

        // WHY: Release source-owned availability worksets before asserting zero retained state and closed native
        // readers.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.Equal(2, creates.Length);

        for (var index = 0; index < catalogs.Count; index++)
        {
            var coordinate = index == 0
                ? "K0"
                : "E0";

            var lookup = Assert.Single(catalogs[index], row => Equals(row["Key_name"], "DokaLookup0"));
            Assert.Equal(coordinate, lookup["Column_name"]);
            Assert.Equal(1, Convert.ToInt32(lookup["Seq_in_index"], CultureInfo.InvariantCulture));
            Assert.Equal(1, Convert.ToInt32(lookup["Non_unique"], CultureInfo.InvariantCulture));
            Assert.Null(lookup["Sub_part"]);
            Assert.Equal("BTREE", lookup["Index_type"]);
            Assert.Contains(
                plans[index],
                row => Convert
                    .ToString(row["possible_keys"], CultureInfo.InvariantCulture)
                    ?
                    .Split(',')
                    .Contains("DokaLookup0", StringComparer.Ordinal) is true);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "ALTER TABLE",
                    StringComparison.Ordinal)
                || command.Sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static DateTime Interpret(
        DateTime value
    )
    {
        s_conversions.Value++;

        return DateTime.SpecifyKind(value.AddHours(2), DateTimeKind.Utc);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_InvalidStoredInterval_FailsTemporalReadAndReleasesItsActualNativeOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using (var changed = database.CreateContext())
        {
            await changed
                .Set<Node>()
                .Where(row => row.GraphId == 7 && row.Id == 4)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Start, s_start.AddHours(1))
                        .SetProperty(row => row.End, s_start),
                    cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .AsOf(s_start)
            .CanReachAsync(1, 2, cancellationToken));

        var structural = await graph
            .Structural()
            .CanReachAsync(1, 2, cancellationToken);

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.ReversedWindow,
            Assert.IsType<GraphTimeException>(failure)
                .Reason);

        Assert.True(structural);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExecuteAsync_MutationDelta_CapturesBothRelationsAtTheInheritedTemporalInstant(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var view = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .AsOf(s_start);

        var writer = view.Mutations();
        var request = writer
            .ReachabilityDelta()
            .WithQueryOptions(new GraphQueryOptions());

        long added = -1;
        long removed = -1;
        List<long>? targets = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Node(2)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                    targets = await effects
                        .Reachability
                        .Removed
                        .Where(change => change.Source.Key == 1)
                        .Select(change => change.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var actual = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.GraphId == 7 && row.Id == 2, cancellationToken);

        // Assert
        Assert.Equal(s_start, request.AsOfUtc);
        Assert.Null(
            request.Structural()
                .AsOfUtc);

        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Equal(0, added);
        Assert.Equal(1, removed);
        Assert.Equal(new long[] { 2 }, targets);
        Assert.False(actual.Present);
        Assert.False(await view.ContainsNodeAsync(2, cancellationToken));
        Assert.True(
            await view
                .Structural()
                .ContainsNodeAsync(2, cancellationToken));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_Declared_ClearAssignmentDisablesItsRuleButMalformedActiveRuleNeverMeansAbsence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        var instant = s_start
            .AddDays(1)
            .AddHours(2.5);

        // Act
        var before = await graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken);

        await context
            .Set<Periodic>()
            .Where(row => row.GraphId == 7)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Enabled, false)
                    .SetProperty(row => row.Count, 0L),
                cancellationToken);

        var cleared = await graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken);

        await context
            .Set<Periodic>()
            .Where(row => row.GraphId == 7)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Enabled, true),
                cancellationToken);

        var malformed = await Record.ExceptionAsync(() => graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken));

        // Assert
        Assert.True(before);
        Assert.False(cleared);
        Assert.IsType<GraphRecurrenceException>(malformed);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("AsOfGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("AsOfNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("AsOfEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Window>()
            .ToTable("AsOfWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Periodic>()
            .ToTable("AsOfPeriods")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Periodic>()
            .Property(row => row.Period)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        model
            .Entity<Calendar>()
            .ToTable("AsOfCalendars")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Cut>()
            .ToTable("AsOfCuts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CalendarCut>()
            .ToTable("AsOfCalendarCuts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model.HasGraph<TemporalGraph>(graph =>
        {
            graph
                .HasIdentity("native.asof")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Time(time => time.UseInputConverter(Interpret));
            graph.Instances<Population>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<Node>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id)
                .Validity(validity => validity
                    .SingleInterval(value => value.Start, value => value.End)
                    .HasPresence(value => value.Present)));

            graph.Edges<Edge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasEdgeKey(value => value.Id)
                .HasSource(value => value.Source)
                .HasTarget(value => value.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(windows => windows
                        .GraphOwnedRows()
                        .HasGraphKey(value => value.GraphId)
                        .HasEdgeKey(value => value.EdgeId)
                        .HasWindow(value => value.Start, value => value.End))
                    .Recurring<Periodic>(rules => rules
                        .HasGraphKey(value => value.GraphId)
                        .HasEdgeKey(value => value.EdgeId)
                        .HasRuleKey(value => value.Id)
                        .OnClearSet(value => value.Enabled, false)
                        .Read(value => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(value.Start, value.End),
                            value.Period,
                            new GraphRecurrenceBounds(value.Count, null, null)))
                        .Exceptions<Cut>(cuts => cuts
                            .GraphOwnedRows()
                            .HasGraphKey(value => value.GraphId)
                            .HasRuleKey(value => value.RuleId)
                            .HasWindow(value => value.Start, value => value.End)))
                    .Recurring<Calendar>(rules => rules
                        .HasGraphKey(value => value.GraphId)
                        .HasEdgeKey(value => value.EdgeId)
                        .HasRuleKey(value => value.Id)
                        .OnClearDeleteRow()
                        .Read(value => new GraphRecurrence.Calendar(
                            new GraphCalendarPattern.Daily(1),
                            value.Zone,
                            value.Anchor,
                            new GraphCalendarWindow.StartWithDuration(
                                TimeSpan.FromHours(14),
                                TimeSpan.FromHours(1)),
                            new GraphClockResolution(
                                GraphClockGap.Error,
                                GraphClockFold.Earlier),
                            GraphGeneratedWindowPolicy.Error,
                            new GraphRecurrenceBounds(value.Count, null, null)))
                        .Exceptions<CalendarCut>(cuts => cuts
                            .GraphOwnedRows()
                            .HasGraphKey(value => value.GraphId)
                            .HasRuleKey(value => value.RuleId)
                            .HasWindow(value => value.Start, value => value.End)))));
        });
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();

        foreach (var graph in new long[] { 7, 8 })
        {
            context.Add(new Population { Id = graph });

            for (var node = 1; node <= 4; node++)
            {
                context.Add(
                    new Node
                    {
                        GraphId = graph,
                        Id = node,
                        Present = node != 3,
                    });
            }

            context.AddRange(
                new Edge
                {
                    GraphId = graph,
                    Id = 101,
                    Source = 1,
                    Target = 2,
                },
                new Edge
                {
                    GraphId = graph,
                    Id = 102,
                    Source = 2,
                    Target = 4,
                },
                new Edge
                {
                    GraphId = graph,
                    Id = 103,
                    Source = 1,
                    Target = 3,
                },
                new Edge
                {
                    GraphId = graph,
                    Id = 104,
                    Source = 4,
                    Target = 1,
                });
        }

        context.Add(
            new Window
            {
                GraphId = 7,
                EdgeId = 101,
                Start = s_start,
                End = s_start.AddHours(1),
            });

        context.Add(
            new Window
            {
                GraphId = 8,
                EdgeId = 104,
                Start = null,
                End = null,
            });

        context.Add(
            new Periodic
            {
                GraphId = 7,
                Id = 1,
                EdgeId = 101,
                Start = s_start.AddHours(2),
                End = s_start.AddHours(3),
                Period = TimeSpan.FromDays(1),
                Count = 2,
            });

        context.Add(
            new Cut
            {
                GraphId = 7,
                RuleId = 1,
                Start = s_start.AddHours(2),
                End = s_start.AddHours(3),
            });

        context.Add(
            new Calendar
            {
                GraphId = 7,
                Id = 1,
                EdgeId = 102,
                Zone = "UTC",
                Anchor = s_start.Date,
                Count = 2,
            });

        context.Add(
            new CalendarCut
            {
                GraphId = 7,
                RuleId = 1,
                Start = s_start
                    .AddHours(4)
                    .AddMinutes(15),
                End = s_start
                    .AddHours(4)
                    .AddMinutes(30),
            });

        await context.SaveChangesAsync(cancellationToken);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TemporalGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public bool Present { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Periodic
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public TimeSpan Period { get; set; }
        public long? Count { get; set; }
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Calendar
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public string Zone { get; set; } = "UTC";
        public DateTime Anchor { get; set; }
        public long? Count { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Cut
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long RuleId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CalendarCut
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long RuleId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
