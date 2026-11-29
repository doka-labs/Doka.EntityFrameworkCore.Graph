namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native structural isolation from mapped temporal rows and raw calendar preparation.</summary>
public sealed class GraphTemporalStructuralIsolationTests
{
    private const long FixtureGraphId = 7;

    private static readonly string[] s_expectedStringIsolationEdgesIsolationGraphsIsolationNodes =
        ["IsolationEdges", "IsolationGraphs", "IsolationNodes"];

    private static readonly AsyncLocal<ActivationObservation?> s_activation = new();
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly's owned native databases and command observations.</summary>
    /// <param name="fixture">The native database owner.</param>
    public GraphTemporalStructuralIsolationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each real terminal for every explicitly selected MariaDB target.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "contains");
                cases.Add(targets[index].Alias, "reachability");
                cases.Add(targets[index].Alias, "shortest");
            }

            return cases;
        }
    }

    /// <summary>Exercises GAP-008 and CW-014 without adding a calendar source or its configuration duties.</summary>
    /// <param name="target">The selected native server profile.</param>
    /// <param name="terminal">The public structural operation to execute.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("CalendarAcceptance", "GAP-008")]
    [Trait("CalendarAcceptance", "CW-014")]
    public Task RunCaseAsync_StructuralTerminals_IgnoreTemporalRowsWithoutACalendarSource(
        string target,
        string terminal
    ) => RunCaseAsync(
        target,
        terminal,
        calendar: false,
        operationCancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Exercises GW-013, CF-010, CP-013, MD-011, RC-018 and RB-020 with actual calendar roles.</summary>
    /// <param name="target">The selected native server profile.</param>
    /// <param name="terminal">The public structural operation to execute.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("CalendarAcceptance", "GW-013")]
    [Trait("CalendarAcceptance", "CF-010")]
    [Trait("CalendarAcceptance", "CP-013")]
    [Trait("CalendarAcceptance", "MD-011")]
    [Trait("CalendarAcceptance", "RC-018")]
    [Trait("CalendarAcceptance", "RB-020")]
    public Task RunCaseAsync_StructuralTerminals_LeaveUnusableCalendarProfilesAndExceptionsUnread(
        string target,
        string terminal
    ) => RunCaseAsync(
        target,
        terminal,
        calendar: true,
        operationCancellationToken: TestContext.Current.CancellationToken);

    private async Task RunCaseAsync(
        string target,
        string terminal,
        bool calendar,
        CancellationToken operationCancellationToken
    )
    {
        // Arrange
        var cancellationToken = operationCancellationToken;
        using var activation = new ActivationObservation();
        Action<ModelBuilder> configure = calendar
            ? ConfigureCalendar
            : ConfigureWithoutCalendar;

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, calendar, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var ordinary = context
            .Graph<TemporalGraph>()
            .InGraph(FixtureGraphId);

        var scope = ordinary.Structural();
        var descriptor = GraphModelMapping.Get(context.Model, typeof(TemporalGraph));
        using var observation = database.Probe.Observe();
        var implicitView = ordinary
            .ReachabilityBetween(1, 3)
            .InspectSupport();

        var support = scope
            .ReachabilityBetween(1, 3)
            .InspectSupport();

        var pathSupport = scope
            .PathsBetween(1, 3)
            .InspectSupport(PathQueryOperation.Shortest);

        bool? positive = null;
        bool? negative = null;
        GraphPathResult<long, long, long>? path = null;
        GraphPathResult<long, long, long>? absentPath = null;

        Assert.Empty(database.Probe.Commands);

        // Act
        switch (terminal)
        {
            case "contains":
                positive = await scope.ContainsNodeAsync(1, cancellationToken);
                negative = await scope.ContainsNodeAsync(99, cancellationToken);
                break;
            case "reachability":
                positive = await scope
                    .ReachabilityBetween(1, 3)
                    .ExecuteAsync(cancellationToken);

                negative = await scope
                    .ReachabilityBetween(3, 1)
                    .ExecuteAsync(cancellationToken);

                break;
            case "shortest":
                path = await scope
                    .PathsBetween(1, 3)
                    .ShortestAsync(cancellationToken);

                absentPath = await scope
                    .PathsBetween(3, 1)
                    .ShortestAsync(cancellationToken);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(terminal));
        }

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, implicitView.Status);
        Assert.Contains(implicitView.Requirements, requirement => requirement.Code == "ExplicitStructuralViewRequired");
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Equal(GraphSupportStatus.Conditional, pathSupport.Status);
        Assert.NotNull(descriptor.TimePolicy);
        Assert.True(descriptor.HasOpaqueTimeConverter);
        Assert.Contains(descriptor.Sources, source => source.Kind is GraphSourceKind.Window);
        Assert.Contains(descriptor.Sources, source => source.Kind is GraphSourceKind.DurationSection);
        Assert.Contains(
            descriptor.Sources,
            source => source.Metadata.ClrType == typeof(PeriodicRow)
                && source.Kind is GraphSourceKind.Recurrence);

        Assert.Contains(
            descriptor.Sources,
            source => source.Metadata.ClrType == typeof(PeriodicExclusion)
                && source.Roles.Any(role => role.Kind is GraphRoleKind.WindowRuleOwner));

        Assert.Equal(
            calendar,
            descriptor.Sources.Any(source => source.Metadata.ClrType == typeof(CalendarRow)
                && source.Kind is GraphSourceKind.Recurrence));

        Assert.Equal(
            calendar,
            descriptor.Sources.Any(source => source.Metadata.ClrType == typeof(CalendarExclusion)
                && source.Roles.Any(role => role.Kind is GraphRoleKind.WindowRuleOwner)));

        if (terminal == "shortest")
        {
            var result = Assert.IsType<GraphPathResult<long, long, long>>(path);
            var missing = Assert.IsType<GraphPathResult<long, long, long>>(absentPath);

            Assert.Equal(GraphPathOutcome.Found, result.Outcome);
            var witness = Assert.IsType<GraphPath<long, long, long>>(result.Path);

            Assert.Equal(2, witness.Count);
            Assert.Equal(new long[] { 1, 2 }, witness.Select(step => step.From.Key));
            Assert.Equal(new long[] { 2, 3 }, witness.Select(step => step.To.Key));
            Assert.Equal(new long[] { 101, 102 }, witness.Select(step => step.Edge.Key));
            Assert.Equal(GraphPathOutcome.NoRoute, missing.Outcome);
            Assert.Null(missing.Path);
        }
        else
        {
            Assert.True(positive);
            Assert.False(negative);
        }

        var commands = database.Probe.Commands;
        Assert.NotEmpty(commands);
        Assert.Contains(commands, command => command.Sql.Contains("`IsolationNodes`", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, command => command.Sql.Contains("`Temporal", StringComparison.Ordinal));

        foreach (var table in new[]
            {
                "IsolationWindows",
                "IsolationDurations",
                "IsolationPeriods",
                "IsolationPeriodExceptions",
                "IsolationCalendars",
                "IsolationCalendarExceptions",
            })
        {
            Assert.DoesNotContain(
                commands,
                command => command.Sql.Contains(
                    $$"""`{{table}}`""",
                    StringComparison.Ordinal));
        }

        var qualifications = commands
            .Where(command => command.Sql.Contains("information_schema.TABLES", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(qualifications);
        Assert.All(
            qualifications,
            command => Assert.Equal(
                s_expectedStringIsolationEdgesIsolationGraphsIsolationNodes,
                command
                    .Parameters
                    .Where(parameter => parameter.Name.StartsWith("@t", StringComparison.Ordinal))
                    .Select(parameter => Assert.IsType<string>(parameter.Value))
                    .Order(StringComparer.Ordinal)));

        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, activation.TimeCalls);
        Assert.Equal(0, activation.CalendarCalls);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    private static void ConfigureWithoutCalendar(
        ModelBuilder model
    ) => Configure(model, calendar: false);

    private static void ConfigureCalendar(
        ModelBuilder model
    ) => Configure(model, calendar: true);

    private static void Configure(
        ModelBuilder model,
        bool calendar
    )
    {
        model
            .Entity<Population>()
            .ToTable("IsolationGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("IsolationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("IsolationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .Property(row => row.TemporalJourneyRule)
            .HasConversion<byte>();

        model
            .Entity<Node>()
            .Property(row => row.TemporalMinimumTransfer)
            .HasConversion<DurationTicksConverter>();

        model
            .Entity<Node>()
            .Property(row => row.TemporalMaximumWait)
            .HasConversion<DurationTicksConverter>();

        model
            .Entity<Edge>()
            .Property(row => row.TemporalTravelDuration)
            .HasConversion<DurationTicksConverter>();

        model
            .Entity<Window>()
            .ToTable("IsolationWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<DurationRow>()
            .ToTable("IsolationDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<DurationRow>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<DurationRow>()
            .Property(row => row.BaseDuration)
            .HasConversion<DurationTicksConverter>();

        model
            .Entity<PeriodicRow>()
            .ToTable("IsolationPeriods")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<PeriodicRow>()
            .Property(row => row.Period)
            .HasConversion<DurationTicksConverter>();

        model
            .Entity<PeriodicExclusion>()
            .ToTable("IsolationPeriodExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        if (calendar)
        {
            model
                .Entity<CalendarRow>()
                .ToTable("IsolationCalendars")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<CalendarRow>()
                .Property(row => row.Zone)
                .HasMaxLength(100);

            model
                .Entity<CalendarRow>()
                .Property(row => row.LocalStart)
                .HasConversion<DurationTicksConverter>();

            model
                .Entity<CalendarRow>()
                .Property(row => row.LocalEnd)
                .HasConversion<DurationTicksConverter>();

            model
                .Entity<CalendarExclusion>()
                .ToTable("IsolationCalendarExceptions")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);
        }

        model.HasGraph<TemporalGraph>(graph =>
        {
            graph
                .HasIdentity("native.temporal-isolation")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Time(time => time
                .UseInputConverter(RejectTimeInput)
                .RejectPrecisionLoss());

            graph.Instances<Population>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<Node>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id)
                .Validity(validity => validity
                    .SingleInterval(value => value.TemporalFromUtc, value => value.TemporalUntilUtc)
                    .HasPresence(value => value.TemporalPresent))
                .TransferRules(value => value.TemporalMinimumTransfer, value => value.TemporalMaximumWait));

            graph.Edges<Edge>(row =>
            {
                row
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.FromId)
                    .HasTarget(value => value.ToId)
                    .JourneyAvailabilityRule(value => value.TemporalJourneyRule)
                    .Durations(TemporalGraph.Travel, duration => duration.Read(value => value.TemporalTravelDuration))
                    .Durations(
                        TemporalGraph.Profile,
                        duration => duration
                            .RequireFifo()
                            .Segments<DurationRow>(section => section
                                .GraphOwnedRows()
                                .HasGraphKey(value => value.GraphId)
                                .HasEdgeKey(value => value.EdgeId)
                                .HasWindow(value => value.FromUtc, value => value.UntilUtc)
                                .HasKind(value => value.Kind)
                                .HasBaseDuration(value => value.BaseDuration)
                                .HasLinearOrigin(value => value.OriginUtc)
                                .HasLinearRate(value => value.ChangeTicks, value => value.ElapsedTicks)));

                row.Validity(validity =>
                {
                    validity
                        .MultipleIntervals()
                        .Intervals<Window>(window => window
                            .GraphOwnedRows()
                            .HasGraphKey(value => value.GraphId)
                            .HasEdgeKey(value => value.EdgeId)
                            .HasWindow(value => value.FromUtc, value => value.UntilUtc))
                        .Recurring<PeriodicRow>(rule => rule
                            .HasGraphKey(value => value.GraphId)
                            .HasEdgeKey(value => value.EdgeId)
                            .HasRuleKey(value => value.Id)
                            .OnClearDeleteRow()
                            .Read(value => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(value.FromUtc, value.UntilUtc),
                                value.Period,
                                new GraphRecurrenceBounds(value.Count, value.LastStartUtc, value.AvailabilityEndUtc)))
                            .Exceptions<PeriodicExclusion>(exception => exception
                                .GraphOwnedRows()
                                .HasGraphKey(value => value.GraphId)
                                .HasRuleKey(value => value.RuleId)
                                .HasWindow(value => value.FromUtc, value => value.UntilUtc)));

                    if (calendar)
                    {
                        validity.Recurring<CalendarRow>(rule => rule
                            .HasGraphKey(value => value.GraphId)
                            .HasEdgeKey(value => value.EdgeId)
                            .HasRuleKey(value => value.Id)
                            .OnClearDeleteRow()
                            .Read(value => RejectCalendar(
                                new GraphRecurrence.Calendar(
                                    new GraphCalendarPattern.Monthly(
                                        value.Step,
                                        value.Day,
                                        GraphMissingDay.Unspecified),
                                    value.Zone,
                                    value.AnchorUtc,
                                    new GraphCalendarWindow.LocalBoundaries(value.LocalStart, value.LocalEnd, 0, null),
                                    new GraphClockResolution(GraphClockGap.Unspecified, GraphClockFold.Unspecified),
                                    GraphGeneratedWindowPolicy.Unspecified,
                                    new GraphRecurrenceBounds(
                                        value.Count,
                                        value.LastStartUtc,
                                        value.AvailabilityEndUtc))))
                            .Exceptions<CalendarExclusion>(exception => exception
                                .GraphOwnedRows()
                                .HasGraphKey(value => value.GraphId)
                                .HasRuleKey(value => value.RuleId)
                                .HasWindow(value => value.FromUtc, value => value.UntilUtc)));
                    }
                });
            });
        });
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        bool calendar,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        var early = new DateTime(
            2001,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var late = new DateTime(
            2035,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        seed.Add(new Population { Id = FixtureGraphId });

        for (var node = 1; node <= 3; node++)
        {
            seed.Add(
                new Node
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                    TemporalPresent = false,
                    TemporalFromUtc = late,
                    TemporalUntilUtc = early,
                    TemporalMinimumTransfer = TimeSpan.FromTicks(-1),
                    TemporalMaximumWait = TimeSpan.FromTicks(-1),
                });
        }

        for (var node = 1; node <= 2; node++)
        {
            var edge = 100 + node;
            seed.Add(
                new Edge
                {
                    GraphId = FixtureGraphId,
                    Id = edge,
                    FromId = node,
                    ToId = node + 1,
                    TemporalTravelDuration = TimeSpan.FromTicks(-100),
                    TemporalJourneyRule = (GraphEdgeAvailabilityRule)255,
                });

            seed.Add(
                new Window
                {
                    GraphId = FixtureGraphId,
                    EdgeId = edge,
                    FromUtc = late,
                    UntilUtc = early,
                });

            seed.Add(
                new DurationRow
                {
                    GraphId = FixtureGraphId,
                    EdgeId = edge,
                    FromUtc = late,
                    UntilUtc = early,
                    Kind = GraphDurationSectionKind.Linear,
                    BaseDuration = TimeSpan.FromTicks(-100),
                    OriginUtc = late,
                    ChangeTicks = 1,
                    ElapsedTicks = 0,
                });

            seed.Add(
                new PeriodicRow
                {
                    GraphId = FixtureGraphId,
                    Id = edge,
                    EdgeId = edge,
                    FromUtc = late,
                    UntilUtc = early,
                    Period = TimeSpan.Zero,
                    Count = 0,
                    LastStartUtc = early,
                    AvailabilityEndUtc = early,
                });

            seed.Add(
                new PeriodicExclusion
                {
                    GraphId = FixtureGraphId,
                    RuleId = edge,
                    FromUtc = late,
                    UntilUtc = early,
                });

            if (calendar)
            {
                // WHY: Legal native values deliberately cannot prepare a usable calendar/profile.
                // Structural presence must not activate validation, zone lookup, policies, count or bounds.
                seed.Add(
                    new CalendarRow
                    {
                        GraphId = FixtureGraphId,
                        Id = edge,
                        EdgeId = edge,
                        Step = 0,
                        Day = 31,
                        Zone = "No-such-graph-calendar-zone",
                        AnchorUtc = late,
                        LocalStart = TimeSpan.FromHours(22),
                        LocalEnd = TimeSpan.FromHours(1),
                        Count = 0,
                        LastStartUtc = early,
                        AvailabilityEndUtc = early,
                    });

                seed.Add(
                    new CalendarExclusion
                    {
                        GraphId = FixtureGraphId,
                        RuleId = edge,
                        FromUtc = late,
                        UntilUtc = early,
                    });
            }
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static DateTime RejectTimeInput(
        DateTime value
    )
    {
        if (s_activation.Value is { } observation)
        {
            observation.TimeCalls++;
        }

        throw new InvalidOperationException("A structural query invoked the graph time input converter.");
    }

    // WHY: The reader expression passes its calendar here; this test reader deliberately rejects every input.
    // ReSharper disable UnusedParameter.Local
    private static GraphRecurrence RejectCalendar(
        GraphRecurrence.Calendar raw
    )
    {
        if (s_activation.Value is { } observation)
        {
            observation.CalendarCalls++;
        }

        throw new InvalidOperationException("A structural query invoked the raw calendar decoder.");
    }

    // ReSharper restore UnusedParameter.Local

    private sealed class ActivationObservation : IDisposable
    {
        private readonly ActivationObservation? _previous = s_activation.Value;

        internal ActivationObservation()
        {
            s_activation.Value = this;
        }

        internal int TimeCalls { get; set; }
        internal int CalendarCalls { get; set; }

        public void Dispose() => s_activation.Value = _previous;
    }

    /// <summary>Declares structural identities alongside temporal roles with no temporal query consumer.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TemporalGraph : GraphAccess<long, long, long>
    {
        /// <summary>Identifies the unused per-edge traversal duration.</summary>
        public static readonly GraphDurations Travel = new("travel");

        /// <summary>Identifies the unused affine duration profile.</summary>
        public static readonly GraphDurations Profile = new("profile");
    }

    /// <summary>Stores native duration ticks independently of the graph input-time converter.</summary>
    public sealed class DurationTicksConverter : ValueConverter<TimeSpan, long>
    {
        /// <summary>Creates a reversible stored-value mapping, including deliberately unusable durations.</summary>
        public DurationTicksConverter() : base(value => value.Ticks, value => TimeSpan.FromTicks(value)) { }
    }

    /// <summary>An existing required graph population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Population()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A node with time-invalid payload independent of its structural membership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets explicit interval presence.</summary>
        public bool TemporalPresent { get; set; }

        /// <summary>Gets or sets the raw inclusive bound.</summary>
        public DateTime? TemporalFromUtc { get; set; }

        /// <summary>Gets or sets the raw exclusive bound.</summary>
        public DateTime? TemporalUntilUtc { get; set; }

        /// <summary>Gets or sets the unused minimum transfer.</summary>
        public TimeSpan TemporalMinimumTransfer { get; set; }

        /// <summary>Gets or sets the unused waiting bound.</summary>
        public TimeSpan? TemporalMaximumWait { get; set; }
    }

    /// <summary>An authoritative edge whose temporal payload cannot make a structural edge disappear.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Edge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the unused journey rule.</summary>
        public GraphEdgeAvailabilityRule TemporalJourneyRule { get; set; }

        /// <summary>Gets or sets the unused traversal duration.</summary>
        public TimeSpan TemporalTravelDuration { get; set; }
    }

    /// <summary>An edge-owned finite window, deliberately reversed in this fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Window()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw inclusive bound.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exclusive bound.</summary>
        public DateTime? UntilUtc { get; set; }
    }

    /// <summary>An affine profile row with a zero denominator that structural execution must never evaluate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DurationRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public DurationRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw departure start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw departure end.</summary>
        public DateTime? UntilUtc { get; set; }

        /// <summary>Gets or sets the stored section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the raw duration at the origin.</summary>
        public TimeSpan BaseDuration { get; set; }

        /// <summary>Gets or sets the raw linear origin.</summary>
        public DateTime OriginUtc { get; set; }

        /// <summary>Gets or sets the signed rate numerator.</summary>
        public long ChangeTicks { get; set; }

        /// <summary>Gets or sets the deliberately unusable denominator.</summary>
        public long ElapsedTicks { get; set; }
    }

    /// <summary>A structured periodic rule with count and both independent end bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PeriodicRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public PeriodicRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scoped rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw first start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw first end.</summary>
        public DateTime? UntilUtc { get; set; }

        /// <summary>Gets or sets the raw elapsed period.</summary>
        public TimeSpan Period { get; set; }

        /// <summary>Gets or sets the raw valid-occurrence bound.</summary>
        public long? Count { get; set; }

        /// <summary>Gets or sets the raw last original start.</summary>
        public DateTime? LastStartUtc { get; set; }

        /// <summary>Gets or sets the raw contribution end.</summary>
        public DateTime? AvailabilityEndUtc { get; set; }
    }

    /// <summary>An exception owned by a structured periodic rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PeriodicExclusion : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public PeriodicExclusion()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning rule.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the raw exception start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exception end.</summary>
        public DateTime? UntilUtc { get; set; }
    }

    /// <summary>A mapped monthly calendar rule with raw window, count and contribution bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CalendarRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public CalendarRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scoped rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw month interval.</summary>
        public int Step { get; set; }

        /// <summary>Gets or sets the original requested day.</summary>
        public int Day { get; set; }

        /// <summary>Gets or sets the deliberately unresolvable zone.</summary>
        public string Zone { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC phase anchor.</summary>
        public DateTime AnchorUtc { get; set; }

        /// <summary>Gets or sets the raw local start boundary.</summary>
        public TimeSpan LocalStart { get; set; }

        /// <summary>Gets or sets the raw local end boundary.</summary>
        public TimeSpan LocalEnd { get; set; }

        /// <summary>Gets or sets the raw logical count.</summary>
        public long? Count { get; set; }

        /// <summary>Gets or sets the raw original-start bound.</summary>
        public DateTime? LastStartUtc { get; set; }

        /// <summary>Gets or sets the raw contribution end.</summary>
        public DateTime? AvailabilityEndUtc { get; set; }
    }

    /// <summary>An exception belonging only to its actual calendar rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CalendarExclusion : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public CalendarExclusion()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning calendar rule.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the raw exception start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exception end.</summary>
        public DateTime? UntilUtc { get; set; }
    }
}
