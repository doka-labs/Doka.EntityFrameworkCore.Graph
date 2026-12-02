namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    private static void Configure(
        ModelBuilder model,
        string scenario
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ValueInstance>()
            .ToTable("ValueGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueNode>()
            .ToTable("ValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueEdge>()
            .ToTable("ValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<ValueEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<ValueEdge>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<ValueEdge>()
            .Property(row => row.DecimalCost)
            .HasPrecision(20, 5);

        if (scenario is "window-owner-scope")
        {
            model
                .Entity<ValueEdge>()
                .HasAlternateKey(row => row.Id);

            ConfigureWindow<ValueWindow>(model, "ValueWindows");
            model
                .Entity<ValueWindow>()
                .Property(row => row.End)
                .HasConversion(
                    new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));
        }

        if (scenario is "mode-invalid")
        {
            model
                .Entity<ValueEdge>()
                .Property(row => row.Mode)
                .HasConversion(
                    new ValueConverter<GraphEdgeAvailabilityRule, int>(
                        value => (int)value,
                        value => (GraphEdgeAvailabilityRule)(value - 1)));
        }

        if (scenario.StartsWith("window-converter", StringComparison.Ordinal))
        {
            var shift = scenario is "window-converter-reversed"
                ? 4
                : 1;

            model
                .Entity<ValueEdge>()
                .Property(row => row.End)
                .HasConversion(
                    new ValueConverter<DateTime, DateTime>(
                        value => value.AddHours(shift),
                        value => value.AddHours(-shift)));
        }

        if (scenario.StartsWith("profile-", StringComparison.Ordinal)
            || scenario is "rule-local-exceptions")
        {
            ConfigureWindow<ValueWindow>(model, "ValueWindows");
            ConfigureSection<ValueSection>(model, "ValueSections");
            ConfigureSection<ValueOtherSection>(model, "ValueOtherSections");
        }

        if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
            || scenario.StartsWith("calendar-", StringComparison.Ordinal)
            || scenario is "rule-local-exceptions")
        {
            model
                .Entity<ValueRule>()
                .HasBaseType((Type?)null)
                .ToTable("ValueRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<ValueRule>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ValueRule>()
                .Property(row => row.Edge)
                .HasMaxLength(96)
                .IsRequired();

            model
                .Entity<ValueRule>()
                .Ignore(row => row.Rule);

            ConfigureWindow<ValueExclusion>(model, "ValueExceptions");
        }

        model.HasGraph<ValueGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<ValueInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<ValueNode>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id);

                if (scenario is "transfer-zero" or "transfer-negative")
                {
                    source.TransferRules(
                        row => TimeSpan.FromTicks(
                            row.TransferTicks
                            - (scenario == "transfer-negative"
                                ? 1
                                : 0)),
                        row => null);
                }

                if (scenario is "wait-negative")
                {
                    source.TransferRules(
                        row => TimeSpan.Zero,
                        row => row.Id == 1
                            ? TimeSpan.FromTicks(-1)
                            : null);
                }
            });

            graph.Edges<ValueEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled);

                if (scenario.StartsWith("cost-", StringComparison.Ordinal))
                {
                    Costs(source, scenario);
                }

                if (scenario.StartsWith("window-", StringComparison.Ordinal)
                    && scenario is not "window-owner-scope")
                {
                    source.Validity(validity => validity
                        .SingleInterval(row => row.Start, row => row.End)
                        .HasPresence(row => row.Present));
                }

                if (scenario is "window-owner-scope")
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<ValueWindow>(window =>
                            window
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)));
                }

                if (scenario.StartsWith("duration-", StringComparison.Ordinal))
                {
                    source.Durations(
                        new GraphDurations("duration"),
                        duration => duration.Read(row =>
                            TimeSpan.FromTicks(
                                row.DurationTicks
                                - (scenario == "duration-negative"
                                    ? 1
                                    : 0))));

                    source.Durations(new GraphDurations("shared-zero"), duration => duration.Constant(TimeSpan.Zero));
                }

                if (scenario is "mode-valid" or "mode-invalid")
                {
                    source.JourneyAvailabilityRule(row => row.Mode);
                }

                if (scenario.StartsWith("profile-", StringComparison.Ordinal))
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<ValueWindow>(window =>
                            window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)));

                    source.Durations(
                        new GraphDurations("profile"),
                        duration =>
                        {
                            duration.Segments<ValueSection>(Section);

                            if (scenario is not "profile-named-separation")
                            {
                                duration.Segments<ValueOtherSection>(Section);
                            }

                            if (scenario is "profile-nonfifo-required")
                            {
                                duration.RequireFifo();
                            }
                        });

                    if (scenario is "profile-named-separation")
                    {
                        source.Durations(
                            new GraphDurations("profile:other"),
                            duration =>
                                duration.Segments<ValueOtherSection>(Section));
                    }
                }

                if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
                    || scenario.StartsWith("calendar-", StringComparison.Ordinal)
                    || scenario is "rule-local-exceptions")
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Recurring<ValueRule>(rule =>
                        {
                            rule
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.Edge)
                                .HasRuleKey(row => row.Id);

                            if (scenario.StartsWith("calendar-", StringComparison.Ordinal))
                            {
                                rule.Read(row => new GraphRecurrence.Calendar(
                                    new GraphCalendarPattern.Daily(
                                        row.Interval
                                        - (scenario == "calendar-pattern-invalid"
                                            ? 2
                                            : 0)),
                                    "UTC",
                                    row.Start!.Value,
                                    new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromHours(1)),
                                    new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Error),
                                    GraphGeneratedWindowPolicy.Error,
                                    default));
                            }
                            else
                            {
                                rule.Read(row => new GraphRecurrence.UtcPeriodic(
                                    new GraphTimeWindow(row.Start, row.End),
                                    TimeSpan.FromTicks(
                                        row.PeriodTicks
                                        - (scenario == "recurrence-period-invalid"
                                            ? 864000000001L
                                            : 0)),
                                    new GraphRecurrenceBounds(1, null, null)));
                            }

                            rule.Exceptions<ValueExclusion>(window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasRuleKey(row => row.Rule)
                                .HasWindow(row => row.Start, row => row.End));
                        }));

                    if (scenario is "rule-local-exceptions")
                    {
                        source.Durations(
                            new GraphDurations("empty-profile"),
                            duration =>
                                duration.Segments<ValueSection>(Section));
                    }
                }
            });

            if (scenario.StartsWith("window-converter", StringComparison.Ordinal))
            {
                // WHY: Stored UTC must bypass this input-only callback; reapplication changes the interval.
                graph.Time(time => time.UseInputConverter(static _ =>
                    throw new InvalidOperationException("Stored UTC was interpreted as external input.")));
            }
        });
    }
}
