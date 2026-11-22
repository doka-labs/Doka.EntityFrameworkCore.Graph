namespace Doka.Graph.Providers.Tests;

/// <summary>Maps an independent Host using public graph declarations and each provider's native EF mappings.</summary>
internal sealed class ProviderContext : DbContext
{
    public ProviderContext(
        DbContextOptions<ProviderContext> options
    )
        : base(options) { }

    internal DbSet<ProviderNode> Nodes => Set<ProviderNode>();
    internal DbSet<ProviderEdge> Edges => Set<ProviderEdge>();
    internal DbSet<ProviderNodeWindow> NodeWindows => Set<ProviderNodeWindow>();
    internal DbSet<ProviderEdgeWindow> EdgeWindows => Set<ProviderEdgeWindow>();
    internal DbSet<ProviderDurationSection> Sections => Set<ProviderDurationSection>();
    internal DbSet<ProviderUtcRule> UtcRules => Set<ProviderUtcRule>();
    internal DbSet<ProviderRuleException> RuleExceptions => Set<ProviderRuleException>();
    internal DbSet<ProviderBulkInput> Inputs => Set<ProviderBulkInput>();

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var nodes = model.Entity<ProviderNode>();
        nodes
            .ToTable("ProviderNodes")
            .HasKey(row => row.Id);

        nodes
            .Property(row => row.Id)
            .ValueGeneratedNever();

        nodes
            .Property(row => row.Name)
            .HasMaxLength(120)
            .HasDefaultValue("node");

        nodes
            .Property(row => row.MinimumTransfer)
            .HasConversion<long>()
            .HasDefaultValue(TimeSpan.Zero);

        nodes
            .Property(row => row.MaximumWait)
            .HasConversion<long>();

        var edges = model.Entity<ProviderEdge>();
        edges
            .ToTable("ProviderEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Label)
            .HasMaxLength(120)
            .HasDefaultValue("edge");

        edges
            .Property(row => row.Cost)
            .HasDefaultValue(1L);

        edges
            .Property(row => row.Fare)
            .HasDefaultValue(1m);

        // WHY: Plain creation tests consume declared native defaults, never CLR property initializers.
        edges
            .Property(row => row.Balance)
            .HasDefaultValue(0L);

        // WHY: Zero is a valid explicit duration. An invalid negative sentinel preserves that zero
        // while still retaining the declared database default for structural library inserts.
        edges
            .Property(row => row.Duration)
            .HasConversion<long>()
            .HasDefaultValue(TimeSpan.FromSeconds(1))
            .HasSentinel(TimeSpan.MinValue);

        edges
            .Property(row => row.AvailabilityRule)
            .HasConversion<byte>()
            .HasDefaultValue(GraphEdgeAvailabilityRule.AtDeparture);

        model
            .Entity<ProviderNodeWindow>()
            .ToTable("ProviderNodeWindows")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderEdgeWindow>()
            .ToTable("ProviderEdgeWindows")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderDurationSection>()
            .ToTable("ProviderDurationSections")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderDurationSection>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<ProviderDurationSection>()
            .Property(row => row.BaseDuration)
            .HasConversion<long>();

        model
            .Entity<ProviderUtcRule>()
            .ToTable("ProviderUtcRules")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderUtcRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProviderUtcRule>()
            .Property(row => row.Period)
            .HasConversion<long>();

        model
            .Entity<ProviderRuleException>()
            .ToTable("ProviderRuleExceptions")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderBulkInput>()
            .ToTable("ProviderBulkInputs")
            .HasKey(row => row.Id);

        model
            .Entity<ProviderBulkInput>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProviderBulkInput>()
            .Property(row => row.Correlation)
            .HasMaxLength(120);

        // WHY: A common CLR contract leaves native storage selection to the actual EF provider.
        // Restoring UTC metadata preserves Host converter compatibility without interpreting input twice.
        var utc = new ValueConverter<DateTime, DateTime>(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType is { } type
                    && (type == typeof(DateTime) || type == typeof(DateTime?)))
                {
                    property.SetValueConverter(utc);
                }
            }
        }

        model.HasGraph<ProviderGraph>(graph =>
        {
            graph
                .HasIdentity("providers.public")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Time(_ => { });
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("ProviderGraphProofs"));

            graph.Nodes<ProviderNode>(node => node
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row)
                .HasData(ProviderGraph.NodeData, data => data.Map(value => value.Name, row => row.Name))
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ProviderNodeProofs"))
                .TransferRules(row => row.MinimumTransfer, row => row.MaximumWait)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ProviderNodeWindow>(window => window
                        .GraphOwnedRows()
                        .HasNodeKey(row => row.NodeId)
                        .HasWindow(row => row.StartUtc, row => row.EndUtc))));

            graph.Edges<ProviderEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .HasData(ProviderGraph.EdgeData, data => data.Map(value => value.Label, row => row.Label))
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ProviderEdgeProofs"))
                .Costs(
                    ProviderGraph.Cost,
                    cost => cost
                        .Read(row => row.Cost)
                        .WriteTo(row => row.Cost))
                .Costs(
                    ProviderGraph.Fare,
                    cost => cost
                        .Read(row => row.Fare)
                        .WriteTo(row => row.Fare))
                .Costs(
                    ProviderGraph.Balance,
                    cost => cost
                        .Read(row => row.Balance)
                        .WriteTo(row => row.Balance))
                .Durations(
                    ProviderGraph.Fixed,
                    duration => duration
                        .Read(row => row.Duration)
                        .WriteTo(row => row.Duration))
                .Durations(
                    ProviderGraph.Profile,
                    duration => duration.Segments<ProviderDurationSection>(section =>
                        section
                            .GraphOwnedRows()
                            .HasEdgeKey(row => row.EdgeId)
                            .HasWindow(row => row.StartUtc, row => row.EndUtc)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.BaseDuration)
                            .HasLinearOrigin(row => row.OriginUtc)
                            .HasLinearRate(row => row.ChangeTicks, row => row.ElapsedTicks)))
                .JourneyAvailabilityRule(row => row.AvailabilityRule)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ProviderEdgeWindow>(window => window
                        .GraphOwnedRows()
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.StartUtc, row => row.EndUtc))
                    .Recurring<ProviderUtcRule>(rule => rule
                        .HasEdgeKey(row => row.EdgeId)
                        .HasRuleKey(row => row.Id)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.StartUtc, row.EndUtc),
                            row.Period,
                            new GraphRecurrenceBounds(row.Count, null, null)))
                        .Exceptions<ProviderRuleException>(window => window
                            .GraphOwnedRows()
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.StartUtc, row => row.EndUtc)))));

            graph.Adjacency(storage => storage
                .ToTables("ProviderAdjacency")
                .CompactNodeReferences());
        });
    }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderGraph : GraphAccess<long, long, long>
{
    internal static GraphData<ProviderNodeData> NodeData { get; } = new("providers.node-data");
    internal static GraphData<ProviderEdgeData> EdgeData { get; } = new("providers.edge-data");
    internal static GraphCosts<long> Cost { get; } = GraphCosts.Int64("providers.cost");
    internal static GraphCosts<decimal> Fare { get; } = GraphCosts.Decimal("providers.fare");
    internal static GraphSignedCosts<long> Balance { get; } = GraphCosts.SignedInt64("providers.balance");
    internal static GraphDurations Fixed { get; } = new("providers.fixed");
    internal static GraphDurations Profile { get; } = new("providers.profile");
}

internal sealed record ProviderNodeData(string Name);

internal sealed record ProviderEdgeData(string Label);

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderNode
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public TimeSpan MinimumTransfer { get; set; }
    public TimeSpan? MaximumWait { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderEdge
{
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Label { get; set; } = string.Empty;
    public long Cost { get; set; } = 1;
    public decimal Fare { get; set; } = 1m;
    public long Balance { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(1);
    public GraphEdgeAvailabilityRule AvailabilityRule { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderNodeWindow
{
    public long Id { get; set; }
    public long NodeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderEdgeWindow
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderDurationSection
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; } = 1;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderUtcRule
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public TimeSpan Period { get; set; }
    public long? Count { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderRuleException
{
    public long Id { get; set; }
    public long RuleId { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderBulkInput
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Correlation { get; set; } = string.Empty;
}
