namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostNodeTransitionTests
{
    private sealed class MoveContext : DbContext
    {
        public MoveContext(
            DbContextOptions<MoveContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            ConfigureNodeRows(model);
            ConfigureEdges(model);
            ConfigureGraph(model);
        }

        private static void ConfigureNodeRows(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<Node>();
            nodes
                .ToTable("MoveNodes")
                .HasKey(row => row.StorageId);

            nodes
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            nodes
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            var writers = model.Entity<Writer>();
            writers
                .ToTable("MoveNodes")
                .HasKey(row => row.StorageId);

            writers
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            writers
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            writers
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            writers
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            nodes
                .HasOne(row => row.Writer)
                .WithOne(row => row.Graph)
                .HasForeignKey<Node>(row => row.StorageId)
                .IsRequired();

            writers
                .Navigation(row => row.Graph)
                .IsRequired();
        }

        private static void ConfigureEdges(
            ModelBuilder model
        )
        {
            var edges = model.Entity<Edge>();
            edges
                .ToTable("MoveEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Label)
                .HasMaxLength(80);

            edges
                .HasOne(row => row.From)
                .WithMany()
                .HasForeignKey(row => row.SourceId)
                .OnDelete(DeleteBehavior.Restrict);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.TargetId)
                .OnDelete(DeleteBehavior.Restrict);
        }

        private static void ConfigureGraph(
            ModelBuilder model
        )
        {
            model.HasGraph<MoveGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.compact-node-move")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<Node>(node => node
                    .HasNodeKey(row => row.CanonicalId)
                    .WhereSource(row => row.Enabled)
                    .HasData(MoveGraph.NodeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Edges<Edge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .HasData(MoveGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Adjacency(storage => storage
                    .ToTables("MoveAdjacency")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()
                    .EnableOnlineRebuild());
            });
        }
    }
}
