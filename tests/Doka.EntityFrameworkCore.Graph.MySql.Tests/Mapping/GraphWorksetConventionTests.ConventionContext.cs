namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionTests
{
    /// <summary>Applies ordinary EF pre-conventions before declaring the independent host graph.</summary>
    public sealed class ConventionContext : DbContext
    {
        /// <summary>Uses the uniquely owned test database's native provider configuration.</summary>
        public ConventionContext(
            DbContextOptions<ConventionContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void ConfigureConventions(
            ModelConfigurationBuilder configurationBuilder
        )
        {
            configurationBuilder
                .Properties<long>()
                .HaveConversion<HostLongConverter>()
                .HaveMaxLength(32);

            configurationBuilder
                .Properties<bool>()
                .HaveConversion<HostBooleanConverter>()
                .HaveMaxLength(3);

            configurationBuilder
                .Properties<Guid>()
                .HaveConversion<HostGuidConverter>()
                .HaveMaxLength(40);
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            var instance = modelBuilder.Entity<ConventionInstance>();
            instance
                .ToTable("ConventionGraphs")
                .UseStorageEngine("InnoDB");

            instance.HasKey(row => row.StorageId);
            instance
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            instance
                .Property(row => row.GraphId)
                .ValueGeneratedNever();

            var node = modelBuilder.Entity<ConventionNode>();
            node
                .ToTable("ConventionNodes")
                .UseStorageEngine("InnoDB");

            node.HasKey(row => row.StorageId);
            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edge = modelBuilder.Entity<ConventionEdge>();
            edge
                .ToTable("ConventionEdges")
                .UseStorageEngine("InnoDB");

            edge.HasKey(row => row.StorageId);
            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<ConventionGraph>(graph =>
            {
                graph
                    .HasIdentity("native.host-conventions")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<ConventionInstance>(source => source.HasGraphKey(row => row.GraphId));
                graph.Nodes<ConventionNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<ConventionEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }
}
