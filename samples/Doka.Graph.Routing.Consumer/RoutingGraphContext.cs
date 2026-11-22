namespace Doka.Graph.Routing.Consumer;

/// <summary>Maps an independent routing Host using public EF and Graph declarations.</summary>
public sealed class RoutingGraphContext : DbContext
{
    /// <summary>Initializes the routing Host with caller-configured provider and Graph services.</summary>
    /// <param name="options">The configured options borrowed by this context.</param>
    public RoutingGraphContext(
        DbContextOptions<RoutingGraphContext> options
    )
        : base(options) { }

    /// <summary>Gets the Host's named stops.</summary>
    public DbSet<RoutingStop> Stops => Set<RoutingStop>();

    /// <summary>Gets original directed links.</summary>
    public DbSet<RoutingLink> Links => Set<RoutingLink>();

    /// <summary>Gets graph-owned stop windows.</summary>
    public DbSet<RoutingStopWindow> StopWindows => Set<RoutingStopWindow>();

    /// <summary>Gets graph-owned link windows.</summary>
    public DbSet<RoutingLinkWindow> LinkWindows => Set<RoutingLinkWindow>();

    /// <summary>Gets graph-owned duration sections.</summary>
    public DbSet<RoutingDurationSection> Sections => Set<RoutingDurationSection>();

    /// <summary>Gets structured elapsed-period rules.</summary>
    public DbSet<RoutingUtcRule> UtcRules => Set<RoutingUtcRule>();

    /// <summary>Gets structured local-calendar rules.</summary>
    public DbSet<RoutingCalendarRule> CalendarRules => Set<RoutingCalendarRule>();

    /// <summary>Gets UTC-rule-local exception windows.</summary>
    public DbSet<RoutingUtcExceptionRow> UtcExceptions => Set<RoutingUtcExceptionRow>();

    /// <summary>Gets calendar-rule-local exception windows.</summary>
    public DbSet<RoutingCalendarExceptionRow> CalendarExceptions => Set<RoutingCalendarExceptionRow>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var mysql = Database.ProviderName == "Doka.EntityFrameworkCore.MySql";

        // WHY: SQL Server caps native decimal precision at 38; the Host still declares scale 28.
        var decimalPrecision = Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer"
            ? 38
            : 65;

        var instantType = Database.ProviderName switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL" => "timestamp(6) with time zone",
            "Microsoft.EntityFrameworkCore.Sqlite" => "TEXT",
            "Microsoft.EntityFrameworkCore.SqlServer" => "datetime2(7)",
            _ => "datetime(6)",
        };

        var stops = modelBuilder.Entity<RoutingStop>();
        stops
            .ToTable("RoutingStops")
            .HasKey(row => row.Id);

        stops
            .Property(row => row.Id)
            .ValueGeneratedNever();

        stops
            .Property(row => row.Name)
            .HasMaxLength(120);

        stops
            .Property(row => row.MinimumTransfer)
            .HasConversion<long>()
            .HasColumnType("bigint");

        stops
            .Property(row => row.MaximumWait)
            .HasConversion<long>()
            .HasColumnType("bigint");

        var links = modelBuilder.Entity<RoutingLink>();
        links
            .ToTable("RoutingLinks")
            .HasKey(row => row.Id);

        links
            .Property(row => row.Id)
            .ValueGeneratedNever();

        links
            .Property(row => row.Label)
            .HasMaxLength(120);

        links
            .Property(row => row.Fare)
            .HasPrecision(decimalPrecision, 28);

        links
            .Property(row => row.Adjustment)
            .HasPrecision(decimalPrecision, 28);

        links
            .Property(row => row.Duration)
            .HasConversion<long>()
            .HasColumnType("bigint");

        links
            .Property(row => row.AvailabilityRule)
            .HasConversion<byte>();

        modelBuilder
            .Entity<RoutingStopWindow>()
            .ToTable("RoutingStopWindows")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingLinkWindow>()
            .ToTable("RoutingLinkWindows")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingDurationSection>()
            .ToTable("RoutingSections")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingDurationSection>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        modelBuilder
            .Entity<RoutingDurationSection>()
            .Property(row => row.BaseDuration)
            .HasConversion<long>()
            .HasColumnType("bigint");

        modelBuilder
            .Entity<RoutingUtcRule>()
            .ToTable("RoutingUtcRules")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingUtcRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        modelBuilder
            .Entity<RoutingUtcRule>()
            .Property(row => row.Period)
            .HasConversion<long>()
            .HasColumnType("bigint");

        modelBuilder
            .Entity<RoutingCalendarRule>()
            .ToTable("RoutingCalendarRules")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingCalendarRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        modelBuilder
            .Entity<RoutingCalendarRule>()
            .Property(row => row.ZoneId)
            .HasMaxLength(120);

        modelBuilder
            .Entity<RoutingCalendarRule>()
            .Property(row => row.LocalStart)
            .HasConversion<long>()
            .HasColumnType("bigint");

        modelBuilder
            .Entity<RoutingCalendarRule>()
            .Property(row => row.WindowDuration)
            .HasConversion<long>()
            .HasColumnType("bigint");

        modelBuilder
            .Entity<RoutingUtcExceptionRow>()
            .ToTable("RoutingUtcExceptions")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<RoutingCalendarExceptionRow>()
            .ToTable("RoutingCalendarExceptions")
            .HasKey(row => row.Id);

        // WHY: Stored native instants can lose Kind; restore UTC without a second input interpretation.
        var utc = new ValueConverter<DateTime, DateTime>(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (mysql)
            {
                modelBuilder
                    .Entity(entity.ClrType)
                    .UseStorageEngine("InnoDB");
            }

            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTime)
                    || property.ClrType == typeof(DateTime?))
                {
                    property.SetColumnType(instantType);
                    property.SetValueConverter(utc);
                }
            }
        }

        modelBuilder.HasGraph<RoutingGraph>(graph =>
        {
            graph
                .HasIdentity("routing.public")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Time(time => time.UseInputConverter(value =>
                DateTime.SpecifyKind(value.AddHours(-2), DateTimeKind.Utc)));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("RoutingInstanceProofs"));

            graph.Nodes<RoutingStop>(node => node
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RoutingStopProofs"))
                .TransferRules(row => row.MinimumTransfer, row => row.MaximumWait)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<RoutingStopWindow>(window => window
                        .GraphOwnedRows()
                        .HasNodeKey(row => row.StopId)
                        .HasWindow(row => row.StartUtc, row => row.EndUtc))));

            graph.Edges<RoutingLink>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RoutingLinkProofs"))
                .Costs(
                    RoutingGraph.Cost,
                    cost => cost
                        .Read(row => row.Cost)
                        .WriteTo(row => row.Cost))
                .Costs(
                    RoutingGraph.Fare,
                    cost => cost
                        .Read(row => row.Fare)
                        .WriteTo(row => row.Fare))
                .Costs(
                    RoutingGraph.Balance,
                    cost => cost
                        .Read(row => row.Balance)
                        .WriteTo(row => row.Balance))
                .Costs(
                    RoutingGraph.Adjustment,
                    cost => cost
                        .Read(row => row.Adjustment)
                        .WriteTo(row => row.Adjustment))
                .Costs(RoutingGraph.Optional, cost => cost.Read(row => row.OptionalCost!.Value))
                .Costs(RoutingGraph.Fallback, cost => cost.Read(row => row.OptionalCost ?? 7L))
                .Durations(
                    RoutingGraph.Fixed,
                    duration => duration
                        .Read(row => row.Duration)
                        .WriteTo(row => row.Duration))
                .Durations(
                    RoutingGraph.Profile,
                    duration => duration
                        .Segments<RoutingDurationSection>(section => section
                            .GraphOwnedRows()
                            .HasEdgeKey(row => row.LinkId)
                            .HasWindow(row => row.StartUtc, row => row.EndUtc)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.BaseDuration)
                            .HasLinearOrigin(row => row.OriginUtc)
                            .HasLinearRate(row => row.ChangeTicks, row => row.ElapsedTicks)))
                .JourneyAvailabilityRule(row => row.AvailabilityRule)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<RoutingLinkWindow>(window => window
                        .GraphOwnedRows()
                        .HasEdgeKey(row => row.LinkId)
                        .HasWindow(row => row.StartUtc, row => row.EndUtc))
                    .Recurring<RoutingUtcRule>(rule => rule
                        .HasEdgeKey(row => row.LinkId)
                        .HasRuleKey(row => row.Id)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.StartUtc, row.EndUtc),
                            row.Period,
                            new GraphRecurrenceBounds(row.Count, row.UntilUtc, null)))
                        .Exceptions<RoutingUtcExceptionRow>(window => window
                            .GraphOwnedRows()
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.StartUtc, row => row.EndUtc)))
                    .Recurring<RoutingCalendarRule>(rule => rule
                        .WhereSource(row => row.Enabled)
                        .HasEdgeKey(row => row.LinkId)
                        .HasRuleKey(row => row.Id)
                        .OnClearSet(row => row.Enabled, false)
                        .Read(row => new GraphRecurrence.Calendar(
                            new GraphCalendarPattern.Monthly(
                                1,
                                row.Day,
                                row.MissingDay),
                            row.ZoneId,
                            row.AnchorUtc,
                            new GraphCalendarWindow.StartWithDuration(row.LocalStart, row.WindowDuration),
                            new GraphClockResolution(row.Gap, row.Fold),
                            row.GeneratedWindow,
                            new GraphRecurrenceBounds(row.Count, null, null)))
                        .Exceptions<RoutingCalendarExceptionRow>(window => window
                            .GraphOwnedRows()
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.StartUtc, row => row.EndUtc)))));

            graph.Adjacency(storage => storage
                .ToTables("RoutingAdjacency")
                .CompactNodeReferences());
        });
    }
}

/// <summary>Names routing roles without exposing Host entity layout in graph references.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingGraph : GraphAccess<long, long, long>
{
    /// <summary>Gets nonnegative integer costs.</summary>
    public static GraphCosts<long> Cost { get; } = GraphCosts.Int64("routing.cost");

    /// <summary>Gets nonnegative decimal fares.</summary>
    public static GraphCosts<decimal> Fare { get; } = GraphCosts.Decimal("routing.fare");

    /// <summary>Gets signed integer balances.</summary>
    public static GraphSignedCosts<long> Balance { get; } = GraphCosts.SignedInt64("routing.balance");

    /// <summary>Gets signed decimal adjustments.</summary>
    public static GraphSignedCosts<decimal> Adjustment { get; } = GraphCosts.SignedDecimal("routing.adjustment");

    /// <summary>Gets optional costs without an inferred replacement value.</summary>
    public static GraphCosts<long> Optional { get; } = GraphCosts.Int64("routing.optional");

    /// <summary>Gets the explicitly mapped seven-unit fallback.</summary>
    public static GraphCosts<long> Fallback { get; } = GraphCosts.Int64("routing.fallback");

    /// <summary>Gets per-edge elapsed durations.</summary>
    public static GraphDurations Fixed { get; } = new("routing.fixed");

    /// <summary>Gets complete constant or affine section profiles, allowing nonFIFO data.</summary>
    public static GraphDurations Profile { get; } = new("routing.profile");
}
