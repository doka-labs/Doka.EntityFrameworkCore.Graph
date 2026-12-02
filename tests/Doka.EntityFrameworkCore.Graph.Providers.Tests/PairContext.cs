namespace Doka.Graph.Providers.Tests;

internal abstract class PairContext : DbContext
{
    internal static readonly string[] Keys = ["alpha", "beta", "gamma", "delta", "omega"];
    private readonly PairProbe _probe;

    protected PairContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options)
    {
        _probe = probe;
    }

    protected abstract bool Installed { get; }

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    ) => optionsBuilder.AddInterceptors(_probe);

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var collation = IdentityNativeCollation.For(Database.ProviderName);
        model
            .Entity<PairInstance>()
            .ToTable("PairInstances")
            .HasKey(row => row.Id);

        model
            .Entity<PairInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var nodes = model.Entity<PairNode>();
        nodes
            .ToTable("PairNodes")
            .HasKey(row => new
            {
                row.Graph,
                row.StorageId,
            });

        nodes
            .Property(row => row.Key)
            .HasMaxLength(96)
            .UseCollation(collation);

        var edges = model.Entity<PairEdge>();
        edges
            .ToTable("PairEdges")
            .HasKey(row => new
            {
                row.Graph,
                row.Id,
            });

        edges
            .Property(row => row.From)
            .HasMaxLength(96)
            .UseCollation(collation);

        edges
            .Property(row => row.To)
            .HasMaxLength(96)
            .UseCollation(collation);

        model.HasGraph<PairGraph>(graph =>
        {
            graph
                .HasIdentity("providers.pair-worksets")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<PairInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<PairNode>(node => node
                .HasGraphKey(row => row.Graph)
                .HasNodeKey(row => row.Key));

            graph.Edges<PairEdge>(edge => edge
                .HasGraphKey(row => row.Graph)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            if (Installed)
            {
                graph.UseInstalledWorksets("PairWork");
            }
        });
    }
}
