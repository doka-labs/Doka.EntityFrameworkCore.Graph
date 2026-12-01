namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMaintenanceConsumerTests
{
    /// <summary>Maps Host rows through public graph declarations without internal metadata access.</summary>
    public sealed class MaintenanceContext : DbContext
    {
        public MaintenanceContext(
            DbContextOptions<MaintenanceContext> options
        )
            : base(options) { }

        /// <summary>Gets authoritative node rows.</summary>
        public DbSet<MaintenanceNode> Nodes => Set<MaintenanceNode>();

        /// <summary>Gets independent authoritative originals.</summary>
        public DbSet<MaintenanceEdge> Edges => Set<MaintenanceEdge>();

        /// <summary>Gets unrelated Host state used to prove explicit save ownership.</summary>
        public DbSet<MaintenanceMarker> Markers => Set<MaintenanceMarker>();

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<MaintenanceNode>()
                .ToTable("ConsumerMaintenanceNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MaintenanceEdge>()
                .ToTable("ConsumerMaintenanceEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MaintenanceMarker>()
                .ToTable("ConsumerMaintenanceMarkers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceMarker>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<MaintenanceGraph>(graph =>
            {
                graph
                    .HasIdentity("consumer.public-maintenance")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<MaintenanceNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<MaintenanceEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage => storage
                    .ToTables("ConsumerMaintenance")
                    .EnableOnlineRebuild());
            });
        }
    }
}
