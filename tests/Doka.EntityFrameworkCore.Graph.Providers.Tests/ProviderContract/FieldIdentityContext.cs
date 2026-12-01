namespace Doka.Graph.Providers.Tests;

internal sealed class FieldIdentityContext : DbContext
{
    public FieldIdentityContext(
        DbContextOptions<FieldIdentityContext> options
    )
        : base(options) { }

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var shadow = model.Entity<ShadowIdentityNode>();
        shadow
            .ToTable("ShadowIdentityNodes")
            .HasKey(row => row.StorageId);

        shadow
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        shadow
            .Property<long>("Canonical")
            .ValueGeneratedNever();

        var field = model.Entity<FieldIdentityNode>();
        field
            .ToTable("FieldIdentityNodes")
            .HasKey(row => row.StorageId);

        field
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        field
            .Property<long>("_identity")
            .HasField("_identity")
            .HasColumnName("Canonical")
            .ValueGeneratedNever();

        model
            .Entity<FieldIdentityEdge>()
            .ToTable("FieldIdentityEdges")
            .HasKey(row => row.Id);

        model
            .Entity<FieldIdentityEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<FieldIdentityGraph>(graph =>
        {
            graph
                .HasIdentity("providers.field-identity")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Nodes<ShadowIdentityNode>(node => node.HasNodeKey<long>("Canonical"));
            graph.Nodes<FieldIdentityNode>(node => node.HasNodeKey<long>("_identity"));
            graph.Edges<FieldIdentityEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }
}
