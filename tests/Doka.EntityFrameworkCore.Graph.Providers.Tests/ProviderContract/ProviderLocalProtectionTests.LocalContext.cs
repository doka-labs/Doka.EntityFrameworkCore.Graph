namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderLocalProtectionTests
{
    private sealed class LocalContext : DbContext
    {
        public LocalContext(
            DbContextOptions<LocalContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<LocalInstance>()
                .ToTable("LocalInstances")
                .HasKey(row => row.Id);

            model
                .Entity<LocalInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalNode>()
                .ToTable("LocalNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<LocalNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalEdge>()
                .ToTable("LocalEdges")
                .HasKey(row => row.Id);

            model
                .Entity<LocalEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalEdge>()
                .Property(row => row.Label)
                .HasMaxLength(120);

            model.HasGraph<LocalGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.local-protection")
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<LocalInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<LocalNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<LocalEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(LocalGraph.Data, data => data.Map(value => value.Label, row => row.Label)));

                graph.Adjacency(storage => storage
                    .ToTables("LocalAdjacency")
                    .CompactNodeReferences());
            });
        }
    }
}
