namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalStructuralIsolationTests
{
    /// <summary>Gets every explicitly selected MariaDB target.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias);
            }

            return cases;
        }
    }

    private async Task<TemporalCase> ArrangeCaseAsync(
        GraphTestResources resources,
        string target,
        bool calendar,
        CancellationToken cancellationToken
    )
    {
        Action<ModelBuilder> configure = calendar
            ? ConfigureCalendar
            : ConfigureWithoutCalendar;

        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        resources.Own(database);
        await SeedAsync(database, calendar, cancellationToken);
        var context = resources.Own(database.CreateContext());
        var transaction = resources.Own(
            await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken));

        var ordinary = context
            .Graph<TemporalGraph>()
            .InGraph(FixtureGraphId);

        var scope = ordinary.Structural();
        var descriptor = GraphModelMapping.Get(context.Model, typeof(TemporalGraph));

        return new TemporalCase(
            calendar,
            database,
            context,
            transaction,
            ordinary,
            scope,
            descriptor);
    }

    private static Support InspectSupport(
        TemporalCase arranged
    )
    {
        var implicitView = arranged
            .Ordinary
            .ReachabilityBetween(1, 3)
            .InspectSupport();

        var support = arranged
            .Scope
            .ReachabilityBetween(1, 3)
            .InspectSupport();

        var pathSupport = arranged
            .Scope
            .PathsBetween(1, 3)
            .InspectSupport(PathQueryOperation.Shortest);

        return new Support(implicitView, support, pathSupport, arranged.Database.Probe.Commands.Count);
    }

    private static void AssertIsolated(
        TemporalCase arranged,
        Support support,
        ActivationObservation activation
    )
    {
        Assert.Equal(0, support.CommandsAfterInspection);
        Assert.Equal(GraphSupportStatus.Unsupported, support.ImplicitView.Status);
        Assert.Contains(
            support.ImplicitView.Requirements,
            requirement => requirement.Code == "ExplicitStructuralViewRequired");

        Assert.Equal(GraphSupportStatus.Conditional, support.Structural.Status);
        Assert.Equal(GraphSupportStatus.Conditional, support.Path.Status);
        Assert.NotNull(arranged.Descriptor.TimePolicy);
        Assert.True(arranged.Descriptor.HasOpaqueTimeConverter);
        Assert.Contains(arranged.Descriptor.Sources, source => source.Kind is GraphSourceKind.Window);
        Assert.Contains(arranged.Descriptor.Sources, source => source.Kind is GraphSourceKind.DurationSection);
        Assert.Contains(
            arranged.Descriptor.Sources,
            source => source.Metadata.ClrType == typeof(PeriodicRow)
                && source.Kind is GraphSourceKind.Recurrence);

        Assert.Contains(
            arranged.Descriptor.Sources,
            source => source.Metadata.ClrType == typeof(PeriodicExclusion)
                && source.Roles.Any(role => role.Kind is GraphRoleKind.WindowRuleOwner));

        Assert.Equal(
            arranged.Calendar,
            arranged.Descriptor.Sources.Any(source => source.Metadata.ClrType == typeof(CalendarRow)
                && source.Kind is GraphSourceKind.Recurrence));

        Assert.Equal(
            arranged.Calendar,
            arranged.Descriptor.Sources.Any(source => source.Metadata.ClrType == typeof(CalendarExclusion)
                && source.Roles.Any(role => role.Kind is GraphRoleKind.WindowRuleOwner)));

        var commands = arranged.Database.Probe.Commands;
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
        Assert.Equal(0, arranged.Database.Probe.HostConstructions);
        Assert.Equal(0, arranged.Database.Probe.HostMaterializations);
        Assert.Equal(0, arranged.Database.Probe.OpenReaders);
        Assert.Empty(arranged.Context.ChangeTracker.Entries());
        Assert.Same(arranged.Transaction, arranged.Context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            arranged.Context.Database.GetDbConnection()
                .State);
    }

    private static void ConfigureWithoutCalendar(
        ModelBuilder model
    ) => Configure(model, calendar: false);

    private static void ConfigureCalendar(
        ModelBuilder model
    ) => Configure(model, calendar: true);
}
