namespace Doka.Graph.Providers.Tests;

internal sealed class CollatedIdentityContext : DbContext
{
    public CollatedIdentityContext(
        DbContextOptions<CollatedIdentityContext> options
    )
        : base(options) { }

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var collation = IdentityNativeCollation.For(Database.ProviderName);
        var nodes = model.Entity<CollatedIdentityNode>();
        nodes
            .ToTable("CollatedNodes")
            .HasKey(row => row.Id);

        nodes
            .Property(row => row.Id)
            .HasMaxLength(96)
            .UseCollation(collation)
            .ValueGeneratedNever();

        var edges = model.Entity<CollatedIdentityEdge>();
        edges
            .ToTable("CollatedEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edges
            .Property(row => row.From)
            .HasMaxLength(96)
            .UseCollation(collation);

        edges
            .Property(row => row.To)
            .HasMaxLength(96)
            .UseCollation(collation);

        model.HasGraph<CollatedIdentityGraph>(graph =>
        {
            graph
                .HasIdentity("providers.native-collation")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Nodes<CollatedIdentityNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<CollatedIdentityEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.UseInstalledWorksets("CollationWork");
        });
    }
}
