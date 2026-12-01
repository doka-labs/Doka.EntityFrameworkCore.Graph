namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostIncrementalTests
{
    private sealed class IncrementalContext : DbContext
    {
        public IncrementalContext(
            DbContextOptions<IncrementalContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<Node>()
                .ToTable("IncrementalNodes")
                .HasKey(row => row.Id);

            model
                .Entity<Node>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Node>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model
                .Entity<Edge>()
                .ToTable("IncrementalEdges")
                .HasKey(row => row.Id);

            model
                .Entity<Edge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Edge>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model.HasGraph<IncrementalGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.incremental-host")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<Node>(node => node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled)
                    .HasData(IncrementalGraph.NodeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Edges<Edge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(IncrementalGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Adjacency(storage => storage.ToTables("IncrementalAdjacency"));
            });
        }
    }
}
