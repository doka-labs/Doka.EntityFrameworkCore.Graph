namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    private sealed class VolatileContext : DbContext
    {
        public VolatileContext(
            DbContextOptions<VolatileContext> options
        )
            : base(options) { }

        internal DbSet<VolatileNode> Nodes => Set<VolatileNode>();
        internal DbSet<VolatileEdge> Edges => Set<VolatileEdge>();
        internal DbSet<VolatileSeed> Inputs => Set<VolatileSeed>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<VolatileNode>();
            nodes
                .ToTable("VolatileNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<VolatileEdge>();
            edges
                .ToTable("VolatileEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var inputs = model.Entity<VolatileSeed>();
            inputs
                .ToTable("VolatileInputs")
                .HasKey(row => row.Id);

            inputs
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .HasDbFunction(() => CancellationSample())
                .HasName("graph_input_cancel_sample");

            model.HasGraph<VolatileGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.shared-volatile-input")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<VolatileNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<VolatileEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(
                        VolatileGraph.Payload,
                        data => data
                            .Map(value => value.FirstSample, row => row.FirstSample)
                            .Map(value => value.SameSample, row => row.SameSample)));
            });
        }
    }
}
