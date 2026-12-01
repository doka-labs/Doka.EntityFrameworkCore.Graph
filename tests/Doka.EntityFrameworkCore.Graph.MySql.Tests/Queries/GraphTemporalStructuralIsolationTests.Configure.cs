namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalStructuralIsolationTests
{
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

    private static GraphRecurrence RejectCalendar(

        // WHY: The reader expression passes its calendar here; this test reader deliberately rejects every input.
        // ReSharper disable once UnusedParameter.Local
        GraphRecurrence.Calendar raw
    )
    {
        if (s_activation.Value is { } observation)
        {
            observation.CalendarCalls++;
        }

        throw new InvalidOperationException("A structural query invoked the raw calendar decoder.");
    }
}
