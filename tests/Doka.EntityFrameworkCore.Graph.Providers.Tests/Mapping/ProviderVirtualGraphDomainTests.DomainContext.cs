namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVirtualGraphDomainTests
{
    private sealed class DomainContext : DbContext
    {
        public DomainContext(
            DbContextOptions<DomainContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            ConfigureInstances(model);
            ConfigureNodeRows(model);
            ConfigureGraph(model);
        }

        private void ConfigureInstances(
            ModelBuilder model
        )
        {
            model
                .Entity<DomainInstance>()
                .ToTable("DomainInstances")
                .HasKey(row => new
                {
                    row.Family,
                    row.Id,
                });

            model
                .Entity<DomainInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var family = model
                .Entity<DomainInstance>()
                .Property(row => row.Family);

            if (Database.IsNpgsql())
            {
                family.HasColumnType("text");
                model.HasCollation("graph_domain", "domain_ci", "und-u-ks-level2", "icu", false);
            }
            else
            {
                family
                    .HasMaxLength(40)
                    .UseCollation(
                        Database.IsSqlite()
                            ? "NOCASE"
                            : "Latin1_General_100_CI_AS");
            }
        }

        private static void ConfigureNodeRows(
            ModelBuilder model
        )
        {
            model
                .Entity<DomainNode>()
                .ToTable("DomainNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<DomainNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DomainOtherNode>()
                .ToTable("DomainOtherNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<DomainOtherNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DomainEdge>()
                .ToTable("DomainEdges")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.FromId,
                    row.ToId,
                });
        }

        private static void ConfigureGraph(
            ModelBuilder model
        )
        {
            var key = GraphKey.Components(
                (DomainScope value) => new
                {
                    value.Family,
                    value.Id,
                },
                parts => new DomainScope(parts.Family, parts.Id));

            model.HasGraph<DomainGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<DomainInstance>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        row.Family,
                        row.Id,
                    }));

                graph.Nodes<DomainNode>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "ALPHA",
                            Id = row.GraphId,
                        })
                    .HasNodeKey(row => row.Id));

                graph.Nodes<DomainOtherNode>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "BETA",
                            Id = row.GraphId,
                        })
                    .HasNodeKey(row => row.Id));

                graph.Edges<DomainEdge>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "ALPHA",
                            Id = row.GraphId,
                        })
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }
}
