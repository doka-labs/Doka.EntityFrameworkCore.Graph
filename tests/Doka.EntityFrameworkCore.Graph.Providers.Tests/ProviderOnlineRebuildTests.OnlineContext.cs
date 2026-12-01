namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    private class OnlineContext : DbContext
    {
        private static readonly ValueConverter<long, string> s_wideReference = new(
            value => value.ToString("D20", CultureInfo.InvariantCulture),
            value => long.Parse(value, CultureInfo.InvariantCulture));

        public OnlineContext(
            DbContextOptions options
        )
            : base(options) { }

        internal DbSet<OnlineNode> Nodes => Set<OnlineNode>();
        internal DbSet<OnlineEdge> Edges => Set<OnlineEdge>();
        protected virtual bool CompactReferences => false;

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<OnlineNode>()
                .ToTable("OnlineNodes")
                .HasKey(row => row.Id);

            model
                .Entity<OnlineNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<OnlineEdge>()
                .ToTable("OnlineEdges")
                .HasKey(row => row.Id);

            model
                .Entity<OnlineEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            if (CompactReferences)
            {
                // WHY: Narrow native long anchors are deliberately reused by production.
                // Broad physical text makes this fixture exercise actual private compact maps
                // while preserving the same typed long graph consumer and exact key values.
                model
                    .Entity<OnlineNode>()
                    .Property(row => row.Id)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Id)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Source)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Target)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);
            }

            model.HasGraph<OnlineGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.online")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<OnlineNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<OnlineEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage =>
                {
                    storage
                        .ToTables("OnlineAdjacency")
                        .EnableOnlineRebuild();

                    if (CompactReferences)
                    {
                        storage
                            .CompactNodeReferences()
                            .CompactOriginalReferences();
                    }
                });
            });

            model.HasGraph<OtherOnlineGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.online.other")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<OnlineNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<OnlineEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }
}
