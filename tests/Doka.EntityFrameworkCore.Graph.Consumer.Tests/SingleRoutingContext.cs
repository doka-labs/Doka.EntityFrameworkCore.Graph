namespace Doka.Graph.Consumer.Tests;

internal sealed class SingleRoutingContext : DbContext
{
    public SingleRoutingContext(
        DbContextOptions<SingleRoutingContext> options
    ) : base(options) { }

    internal DbSet<SingleRoutingStop> Stops => Set<SingleRoutingStop>();
    internal DbSet<SingleRoutingLink> Links => Set<SingleRoutingLink>();
    internal DbSet<RoutingDurationSection> Sections => Set<RoutingDurationSection>();

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        ConfigureHostRows(model);
        UseMicrosecondDateTimes(model);
        ConfigureGraph(model);
    }

    private static void ConfigureHostRows(
        ModelBuilder model
    )
    {
        model
            .Entity<SingleRoutingStop>()
            .ToTable("SingleStops")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SingleRoutingStop>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var link = model.Entity<SingleRoutingLink>();
        link
            .ToTable("SingleLinks")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        link
            .Property(row => row.Id)
            .ValueGeneratedNever();

        link
            .Property(row => row.Label)
            .HasMaxLength(120);

        var section = model.Entity<RoutingDurationSection>();
        section
            .ToTable("SingleSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        section
            .Property(row => row.Kind)
            .HasConversion<byte>();

        section
            .Property(row => row.BaseDuration)
            .HasConversion<long>()
            .HasColumnType("bigint");
    }

    private static void UseMicrosecondDateTimes(
        ModelBuilder model
    )
    {
        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTime)
                    || property.ClrType == typeof(DateTime?))
                {
                    property.SetColumnType("datetime(6)");
                }
            }
        }
    }

    private static void ConfigureGraph(
        ModelBuilder model
    )
    {
        model.HasGraph<SingleRoutingGraph>(graph =>
        {
            graph
                .HasIdentity("routing.single")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("SingleInstanceProofs"));

            graph.Nodes<SingleRoutingStop>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("SingleStopProofs")));

            graph.Edges<SingleRoutingLink>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("SingleLinkProofs"))
                .Validity(validity => validity
                    .SingleInterval(row => row.StartUtc, row => row.EndUtc)
                    .HasPresence(row => row.Present))
                .Durations(
                    SingleRoutingGraph.Profile,
                    duration => duration
                        .RequireFifo()
                        .Segments<RoutingDurationSection>(row => row
                            .GraphOwnedRows()
                            .HasEdgeKey(value => value.LinkId)
                            .HasWindow(value => value.StartUtc, value => value.EndUtc)
                            .HasKind(value => value.Kind)
                            .HasBaseDuration(value => value.BaseDuration)
                            .HasLinearOrigin(value => value.OriginUtc)
                            .HasLinearRate(value => value.ChangeTicks, value => value.ElapsedTicks))));
        });
    }
}
