namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    /// <summary>Declares ordinary host mappings once per context type and current mutable tenant parameters.</summary>
    public sealed class QualificationContext : DbContext
    {
        /// <summary>Uses the owned database's native provider options.</summary>
        public QualificationContext(
            DbContextOptions<QualificationContext> options
        ) : base(options) { }

        /// <summary>Gets or sets the host tenant before executing a rented context's queries.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the current host flag before executing a rented context's queries.</summary>
        public bool IncludeDisabled { get; set; }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<GapInstance>()
                .ToTable("GapGraphs")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<GapInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            ConfigureJoined(modelBuilder);
            ConfigureProjection(modelBuilder);
            ConfigureTenant(modelBuilder);
        }

        private static void ConfigureJoined(
            ModelBuilder model
        )
        {
            var node = model.Entity<JoinedPrincipal>();
            node
                .ToTable("GapJoinedPrincipals")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            var edge = model.Entity<JoinedOriginal>();
            edge
                .ToTable("GapJoinedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge
                .HasOne(row => row.Source)
                .WithMany()
                .HasForeignKey(row => row.FromStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            edge
                .HasOne(row => row.Target)
                .WithMany()
                .HasForeignKey(row => row.ToStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            model.HasGraph<JoinedGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.principal")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<JoinedPrincipal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.PublicId)
                    .WhereSource(row => row.Participates));

                graph.Edges<JoinedOriginal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSourceReference(row => row.Source)
                    .HasTargetReference(row => row.Target));
            });
        }

        private void ConfigureProjection(
            ModelBuilder model
        )
        {
            var host = model.Entity<ProjectedHost>();
            host
                .ToTable("GapProjectedHosts")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            host
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            host.HasQueryFilter(row => row.TenantId == TenantId && row.Enabled);
            var node = model.Entity<Participation>();
            node
                .ToTable("GapParticipations")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            node
                .HasOne(row => row.Host)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.HostScope,
                    row.HostStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.HostScope,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            var edge = model.Entity<ParticipationEdge>();
            edge
                .ToTable("GapParticipationEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model.HasGraph<ParticipationGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.projection")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Participation>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .HasEntity(row => row.Host));

                graph.Edges<ParticipationEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });

            model.HasGraph<ProjectedHostGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.other-host")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.HostNodes<ProjectedHost>(source => source
                    .HasGraphKey(row => row.HostScope)
                    .HasNodeKey(row => row.PublicId)
                    .WhereSource(row => row.SecondGraphMember));
            });
        }

        private void ConfigureTenant(
            ModelBuilder model
        )
        {
            var node = model.Entity<TenantNode>();
            node
                .ToTable("GapTenantNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            node.HasQueryFilter("Enabled", row => row.Enabled || IncludeDisabled);
            var edge = model.Entity<TenantEdge>();
            edge
                .ToTable("GapTenantEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            edge.HasQueryFilter("Enabled", row => row.Enabled || IncludeDisabled);
            model.HasGraph<TenantGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.pooled")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<TenantNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<TenantEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }
}
