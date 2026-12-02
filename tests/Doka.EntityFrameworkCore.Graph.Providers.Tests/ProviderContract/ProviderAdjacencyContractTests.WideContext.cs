namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    private sealed class WideContext : DbContext
    {
        public WideContext(
            DbContextOptions<WideContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<WideNode>();
            nodes
                .ToTable("WideNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength()
                .ValueGeneratedNever();

            var edges = model.Entity<WideEdge>();
            edges
                .ToTable("WideEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength()
                .ValueGeneratedNever();

            edges
                .Property(row => row.Source)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength();

            edges
                .Property(row => row.Target)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength();

            edges
                .Property(row => row.Kind)
                .HasConversion<byte>();

            model.HasGraph<WideGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.compact-wide")
                    .FixedInstance(1L)
                    .IsMixed()
                    .IsMultigraph();

                graph.Nodes<WideNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<WideEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasKind(row => row.Kind));

                graph.Adjacency(storage => storage
                    .ToTables("WideAdjacency")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            });
        }
    }
}
