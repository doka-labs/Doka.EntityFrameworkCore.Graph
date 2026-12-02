namespace Doka.Graph.Providers.Tests;

internal sealed class SeekIdentityContext<TLocator> : DbContext
    where TLocator : notnull
{
    private readonly IdentitySeekProbe _probe;

    public SeekIdentityContext(
        DbContextOptions<SeekIdentityContext<TLocator>> options,
        IdentitySeekProbe probe
    )
        : base(options)
    {
        _probe = probe;
    }

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    ) => optionsBuilder.AddInterceptors(_probe);

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        model
            .Entity<SeekIdentityNode>()
            .ToTable("SeekNodes")
            .HasKey(row => row.Id);

        model
            .Entity<SeekIdentityNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edges = model.Entity<SeekIdentityEdge<TLocator>>();
        edges
            .ToTable("SeekEdges")
            .HasKey(row => row.StorageId);

        edges
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (typeof(TLocator) == typeof(byte[]))
        {
            edges
                .Property(row => row.StorageId)
                .HasMaxLength(16);
        }
        else if (typeof(TLocator) == typeof(string))
        {
            edges
                .Property(row => row.StorageId)
                .HasMaxLength(32)
                .UseCollation(IdentityNativeCollation.For(Database.ProviderName));
        }

        model.HasGraph<SeekIdentityGraph>(graph =>
        {
            graph
                .HasIdentity("providers.native-seek")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Nodes<SeekIdentityNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<SeekIdentityEdge<TLocator>>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }
}
