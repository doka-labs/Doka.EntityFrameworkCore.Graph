namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMappedVersionTests
{
    private sealed class MappedVersionContext<TGraph>
        : DbContext
        where TGraph : GraphAccess<long, long, long>, new()
    {
        public MappedVersionContext(
            DbContextOptions<MappedVersionContext<TGraph>> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<VersionInstance>()
                .ToTable("VersionInstances")
                .HasKey(row => row.Id);

            model
                .Entity<VersionInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionNode>()
                .ToTable("VersionNodes")
                .HasKey(row => row.Id);

            model
                .Entity<VersionNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionEdge>()
                .ToTable("VersionEdges")
                .HasKey(row => row.Id);

            model
                .Entity<VersionEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionEdge>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model.HasGraph<TGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<VersionInstance>(instance =>
                {
                    instance
                        .HasGraphKey(row => row.Id)
                        .HasIncarnation(row => row.Epoch);

                    if (typeof(TGraph) == typeof(InstanceGraph))
                    {
                        instance.HasVersion(row => row.Revision);
                    }
                });

                graph.Nodes<VersionNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<VersionEdge>(edge =>
                {
                    edge
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Id)
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target)
                        .HasData(LabelData, data => data.Map(value => value.Value, row => row.Label));

                    if (typeof(TGraph) == typeof(OwnerGraph))
                    {
                        edge
                            .HasVersion(row => row.Revision)
                            .HasIncarnation(row => row.Epoch);
                    }
                });
            });
        }
    }
}
