namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
    private sealed class ComparisonContext
        : DbContext
    {
        public ComparisonContext(
            DbContextOptions<ComparisonContext> options,
            string layout
        )
            : base(options)
        {
            Layout = layout;
            Commands = new ConcurrentQueue<Command>();
        }

        internal string Layout { get; }
        internal ConcurrentQueue<Command> Commands { get; }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var node = model
                .Entity<ComparisonNode>()
                .ToTable("CompareNodes");

            node.HasKey(row => row.Id);
            node
                .Property(row => row.Id)
                .HasMaxLength(136)
                .ValueGeneratedNever();

            var edge = model
                .Entity<ComparisonOriginal>()
                .ToTable("CompareOriginals");

            edge.HasKey(row => row.Id);
            edge
                .Property(row => row.Id)
                .HasMaxLength(136)
                .ValueGeneratedNever();

            edge
                .Property(row => row.Source)
                .HasMaxLength(136);

            edge
                .Property(row => row.Target)
                .HasMaxLength(136);

            if (Layout is "online-both-simple")
            {
                model.HasGraph<ComparisonSimpleGraph>(Definition);
            }
            else
            {
                model.HasGraph<ComparisonGraph>(Definition);
            }

            void Definition<TGraph>(
                GraphModelBuilder<TGraph> graph
            )
                where TGraph : GraphAccess
            {
                graph
                    .HasIdentity("providers.comparison-wide")
                    .FixedInstance(1L)
                    .IsDirected();

                if (typeof(TGraph) == typeof(ComparisonGraph))
                {
                    graph.IsMultigraph();
                }

                graph.Nodes<ComparisonNode>(source => source.HasNodeKey(row => row.Id));
                graph.Edges<ComparisonOriginal>(source =>
                {
                    source
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target);

                    if (typeof(TGraph) == typeof(ComparisonGraph))
                    {
                        source.HasEdgeKey(row => row.Id);
                    }
                });

                if (Layout is not "direct")
                {
                    graph.Adjacency(adjacency =>
                    {
                        adjacency.ToTables("CompareAdj");

                        if (Layout is "online-both" or "online-both-simple")
                        {
                            adjacency.EnableOnlineRebuild();
                        }

                        if (Layout is "nodes" or "both" or "online-both" or "online-both-simple")
                        {
                            adjacency.CompactNodeReferences();
                        }

                        if (Layout is "originals" or "both" or "online-both" or "online-both-simple")
                        {
                            adjacency.CompactOriginalReferences();
                        }
                    });
                }
            }
        }
    }
}
