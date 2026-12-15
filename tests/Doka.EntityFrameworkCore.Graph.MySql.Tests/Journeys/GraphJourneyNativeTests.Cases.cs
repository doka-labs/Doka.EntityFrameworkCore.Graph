namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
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

    private static void Configure(
        ModelBuilder model,
        string scenario
    )
    {
        ConfigureEntities(model, scenario);
        ConfigureGraph(model, scenario);
    }

    private static void ConfigureEntities(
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
    }

    private static void ConfigureGraph(
        ModelBuilder model,
        string scenario
    )
    {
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
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `JourneyInstances` (`Id`) VALUES (7)",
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

        var edges = EdgesFor(scenario);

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

        var sections = SectionsFor(scenario);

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

    private static JourneyEdge[] EdgesFor(
        string scenario
    ) => scenario switch
    {
        "ties" => [CreateEdge(1, 1, 2, 10), CreateEdge(2, 2, 3, 10), CreateEdge(3, 1, 3, 20)],
        "waiting" => [CreateEdge(1, 1, 2, 0), CreateEdge(2, 2, 3, 0, 20, 30)],
        "revisit" => [CreateEdge(1, 1, 2, 10), CreateEdge(2, 2, 1, 10), CreateEdge(3, 1, 3, 0, 20, 30)],
        "affine" => [CreateEdge(1, 1, 2, 0, 0, 30), CreateEdge(2, 2, 3, 0, 30, 40)],
        "nonfifo" or "fifo-required" => [CreateEdge(1, 1, 3, 0, 0, 20)],
        "missing-unavailable" => [CreateEdge(1, 1, 3, 0, 100, 110)],
        "missing-available" => [CreateEdge(1, 1, 3, 0)],
        "negative-unavailable" => [CreateEdge(1, 1, 3, -1, 100, 110)],
        "negative-available" => [CreateEdge(1, 1, 3, -1)],
        "conflict-unavailable" => [CreateEdge(1, 1, 3, 0, 100, 110)],
        "conflict-available" => [CreateEdge(1, 1, 3, 0, 0, 20)],
        "heterogeneous-unavailable" or "heterogeneous-filtered" => [CreateEdge(1, 1, 3, 10)],
        "heterogeneous-applicable" => [CreateEdge(1, 1, 2, 10)],
        "throughout" or "override" => [CreateEdge(1, 1, 3, 20, 0, 10)],
        "transfer" or "maximum-stay" => [CreateEdge(1, 1, 2, 10), CreateEdge(2, 2, 3, 10)],
        _ => throw new InvalidOperationException("Unknown journey seed."),
    };

    private static List<JourneySection> SectionsFor(
        string scenario
    )
    {
        List<JourneySection> sections = [];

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

        return sections;
    }

    private static DateTime At(
        long ticks
    ) => s_epoch.AddTicks(ticks);

    private static JourneyEdge CreateEdge(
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
            CancellationToken cancellationToken = default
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
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JourneyGraph : GraphAccess<long, int, int>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class JourneyInstance
    {
        public long Id { get; set; }
    }
}
