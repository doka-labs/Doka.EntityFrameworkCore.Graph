namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostDependencyTests
{
    private sealed class DependencyContext : DbContext
    {
        public DependencyContext(
            DbContextOptions<DependencyContext> options
        ) : base(options) { }

        internal DbSet<DependencyNode> Nodes => Set<DependencyNode>();
        internal DbSet<DependencyPrincipal> Principals => Set<DependencyPrincipal>();
        internal DbSet<DependencyRule> Rules => Set<DependencyRule>();
        internal DbSet<DependencyEdge> Edges => Set<DependencyEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            ConfigureNodeRows(model);
            ConfigureRules(model);
            ConfigureEdges(model);
            ConfigureGraph(model);
        }

        private static void ConfigureNodeRows(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<DependencyNode>();
            nodes
                .ToTable("DependencyNodes")
                .HasKey(row => row.StorageId);

            nodes
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            nodes
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            var principals = model.Entity<DependencyPrincipal>();
            principals
                .ToTable("DependencyNodes")
                .HasKey(row => row.StorageId);

            principals
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            principals
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            principals
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            principals
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            // WHY: Adjacency's graph read witness legitimately uses a composite EF principal key.
            // The existing Host writer maps the same column as mutable payload, rather than
            // attempting to mutate an EF key on the read alias. No graph FK is weakened.
            nodes
                .HasOne(row => row.Principal)
                .WithOne(row => row.Graph)
                .HasForeignKey<DependencyNode>(row => row.StorageId)
                .IsRequired();

            principals
                .Navigation(row => row.Graph)
                .IsRequired();
        }

        private static void ConfigureRules(
            ModelBuilder model
        )
        {
            var rules = model.Entity<DependencyRule>();
            rules
                .ToTable("DependencyRules")
                .HasKey(row => row.Id);

            rules
                .Property(row => row.Id)
                .ValueGeneratedNever();

            rules
                .HasOne<DependencyNode>()
                .WithMany(row => row.Rules)
                .HasForeignKey(row => row.NodeStorageId)
                .OnDelete(DeleteBehavior.Restrict);
        }

        private static void ConfigureEdges(
            ModelBuilder model
        )
        {
            var edges = model.Entity<DependencyEdge>();
            edges
                .ToTable("DependencyEdges")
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
                .HasForeignKey(row => row.FromStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.ToStorageId)
                .OnDelete(DeleteBehavior.Restrict);
        }

        private static void ConfigureGraph(
            ModelBuilder model
        )
        {
            model.HasGraph<DependencyGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.nonlocal-host")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("DependencyGraphProofs"));

                graph.Nodes<DependencyNode>(node => node
                    .HasNodeKey(row => row.CanonicalId)
                    .WhereSource(row => row.ScopeId == 1 && row.Rules.Any(rule => rule.Enabled))
                    .HasData(DependencyGraph.NodeData, data => data.Map(value => value.Value, row => row.Label))
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("DependencyNodeProofs")));

                graph.Edges<DependencyEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .HasData(DependencyGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label))
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("DependencyEdgeProofs")));

                graph.HasHostReadProof<long>(
                    "nonlocal-host",
                    proof => proof
                        .FromPrivateInstance()
                        .Nodes<DependencyNode>()
                        .Edges<DependencyEdge>()
                        .FixedDependency<DependencyPrincipal>()
                        .FixedDependency<DependencyRule>());

                graph.Adjacency(storage => storage.ToTables("DependencyAdjacency"));
            });
        }
    }
}
