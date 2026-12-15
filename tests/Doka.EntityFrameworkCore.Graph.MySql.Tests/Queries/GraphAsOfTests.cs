namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAsOfTests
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

    private static DateTime Interpret(
        DateTime value
    )
    {
        s_conversions.Value++;

        return DateTime.SpecifyKind(value.AddHours(2), DateTimeKind.Utc);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        ConfigureEntities(model);
        ConfigureGraph(model);
    }

    private static void ConfigureEntities(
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
            .HasConversion(value => value.Ticks, value => TimeSpan.FromTicks(value));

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
    }

    private static void ConfigureGraph(
        ModelBuilder model
    )
    {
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
                            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(14), TimeSpan.FromHours(1)),
                            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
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

        AddGraphRows(context);
        AddTemporalRules(context);

        await context.SaveChangesAsync(cancellationToken);
    }

    private static void AddGraphRows(
        NativeContext context
    )
    {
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
    }

    private static void AddTemporalRules(
        NativeContext context
    )
    {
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
