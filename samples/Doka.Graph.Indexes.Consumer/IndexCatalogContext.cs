namespace Doka.Graph.Indexes.Consumer;

/// <summary>Maps four optional indexes over the same ordinary Host point rows.</summary>
public sealed class IndexCatalogContext : DbContext
{
    /// <summary>Uses the Host's configured native provider and graph services.</summary>
    /// <param name="options">The complete Host context options.</param>
    public IndexCatalogContext(
        DbContextOptions<IndexCatalogContext> options
    ) : base(options) { }

    /// <summary>Gets authoritative graph-instance rows.</summary>
    public DbSet<PointCatalog> Catalogs => Set<PointCatalog>();

    /// <summary>Gets authoritative point rows.</summary>
    public DbSet<CatalogPoint> Points => Set<CatalogPoint>();

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default
    ) => this.SaveGraphHostChangesAsync(
        operationCancellationToken => base.SaveChangesAsync(acceptAllChangesOnSuccess, operationCancellationToken),
        cancellationToken);

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        modelBuilder
            .Entity<PointCatalog>()
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<PointCatalog>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var points = modelBuilder.Entity<CatalogPoint>();
        points.HasKey(row => new
        {
            row.CatalogId,
            row.Id,
        });

        points
            .Property(row => row.Id)
            .ValueGeneratedNever();

        points
            .Property(row => row.Name)
            .HasMaxLength(120);

        modelBuilder.HasGraph<PointCatalogGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<PointCatalog>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<CatalogPoint>(node =>
            {
                node
                    .HasGraphKey(row => row.CatalogId)
                    .HasNodeKey(row => row.Id)
                    .HasEntity(row => row);

                node.HasKdIndex(
                    "nearby-fixed",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Where(row => row.Active)
                        .Axis(row => row.X)
                        .Axis(row => row.Y));

                node.HasKdIndex(
                    "nearby-live",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Database)
                        .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                        .Where(row => row.Active)
                        .Axis(row => row.X)
                        .Axis(row => row.Y)
                        .ToTables("CatalogNearby", null));

                node.HasOrderedIndex<long?>(
                    "priority-fixed",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Database)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Where(row => row.Active)
                        .Key(row => row.Priority)
                        .Nulls(GraphNodeIndexNullOrder.First)
                        .ToTables("CatalogPriority", null));

                node.HasOrderedIndex<long?>(
                    "priority-live",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                        .Where(row => row.Active)
                        .Key(row => row.Priority)
                        .Nulls(GraphNodeIndexNullOrder.First));
            });
        });
    }
}
