namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Maps a converted node key and a genuine migration-owned spatial index.</summary>
    public sealed class StorageContext : DbContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public StorageContext(
            DbContextOptions<StorageContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Scope>()
                .HasKey(row => row.Id);

            // WHY: Keep span-based parsing in a normal method; expression trees cannot contain ref-struct values.
            modelBuilder
                .Entity<Node>()
                .Property(row => row.Id)
                .HasConversion(
                    value => "n" + value.ToString(CultureInfo.InvariantCulture),
                    value => DecodeKey(value));

            modelBuilder.HasGraph<StorageGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Scope>(scope => scope.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node =>
                {
                    node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    node.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X)
                            .ToTables("StorageSpatial_", null));

                    node.HasOrderedIndex<string>(
                        "ordered",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Label)
                            .ToTables("StorageOrdered_", null));
                });
            });
        }

        private static long DecodeKey(
            string value
        ) => long.Parse(value.AsSpan(1), CultureInfo.InvariantCulture);
    }
}
