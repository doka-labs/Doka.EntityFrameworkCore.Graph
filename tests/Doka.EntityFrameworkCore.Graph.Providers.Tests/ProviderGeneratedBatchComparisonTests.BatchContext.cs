namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderGeneratedBatchComparisonTests
{
    private sealed class BatchContext : DbContext
    {
        public BatchContext(
            DbContextOptions<BatchContext> options
        )
            : base(options) { }

        internal DbSet<BatchNode> Nodes => Set<BatchNode>();
        internal DbSet<BatchEdge> Edges => Set<BatchEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<BatchNode>()
                .ToTable("BatchNodes")
                .HasKey(row => row.Id);

            model
                .Entity<BatchNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<BatchEdge>()
                .ToTable("BatchEdges")
                .HasKey(row => row.Id);

            model
                .Entity<BatchEdge>()
                .Property(row => row.Token)
                .HasMaxLength(64)
                .HasDefaultValue("stored-token");

            model
                .Entity<BatchEdge>()
                .Property(row => row.Payload)
                .HasMaxLength(64)
                .HasDefaultValue("default");

            model
                .Entity<BatchEdge>()
                .Property(row => row.Amount)
                .HasDefaultValue(0L);

            var key = GraphKey.Components(
                (BatchKey value) => new
                {
                    value.Id,
                    value.Token,
                },
                parts => new BatchKey(parts.Id, parts.Token));

            model.HasGraph<BatchGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.generated-batch")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<BatchNode>(node => node
                    .WhereSource(row => row.Enabled)
                    .HasNodeKey(row => row.Id));

                graph.Edges<BatchEdge>(edge => edge
                    .HasEdgeKey(
                        key,
                        row => new
                        {
                            row.Id,
                            row.Token,
                        })
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(
                        BatchGraph.Data,
                        data => data
                            .Map(value => value.Payload, row => row.Payload)
                            .Map(value => value.Amount, row => row.Amount)));
            });
        }
    }
}
