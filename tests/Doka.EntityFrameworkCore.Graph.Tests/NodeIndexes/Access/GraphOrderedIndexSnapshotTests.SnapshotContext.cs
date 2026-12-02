namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Declares a nullable typed ordered index with explicit null placement.</summary>
    public class SnapshotContext : DbContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public SnapshotContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the model-specific sort direction.</summary>
        protected virtual bool IsDescending => false;

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Scope>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Converted)
                .HasConversion(
                    value => "r" + value.ToString(CultureInfo.InvariantCulture),
                    value => ParseConverted(value));

            modelBuilder.HasGraph<SnapshotGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Scope>(scope => scope.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node =>
                {
                    node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    node.HasOrderedIndex<long?>(
                        "rank",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Rank)
                            .Descending(IsDescending)
                            .Nulls(
                                IsDescending
                                    ? GraphNodeIndexNullOrder.Last
                                    : GraphNodeIndexNullOrder.First)
                            .ToTables("SnapshotRank_", null));

                    var shape = GraphKey.Components(
                        (CompositeKey key) => new
                        {
                            key.Rank,
                            key.Label,
                        },
                        parts => new CompositeKey(parts.Rank, parts.Label));

                    node.HasOrderedIndex<CompositeKey>(
                        "composite",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(
                                shape,
                                row => new
                                {
                                    row.Rank,
                                    row.Label,
                                })
                            .Descending(IsDescending)
                            .Nulls(
                                IsDescending
                                    ? GraphNodeIndexNullOrder.Last
                                    : GraphNodeIndexNullOrder.First)
                            .ToTables("SnapshotComposite_", null));

                    node.HasOrderedIndex<long>(
                        "converted",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Converted)
                            .Descending(IsDescending)
                            .ToTables("SnapshotConverted_", null));
                });
            });
        }

        private static long ParseConverted(
            string value
        ) => long.Parse(value.AsSpan(1), CultureInfo.InvariantCulture);
    }
}
