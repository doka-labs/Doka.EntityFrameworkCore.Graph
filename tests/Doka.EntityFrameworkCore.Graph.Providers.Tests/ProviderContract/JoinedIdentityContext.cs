namespace Doka.Graph.Providers.Tests;

internal sealed class JoinedIdentityContext : DbContext
{
    public JoinedIdentityContext(
        DbContextOptions<JoinedIdentityContext> options
    )
        : base(options) { }

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var nodes = model.Entity<JoinedIdentityNode>();
        nodes
            .ToTable("JoinedIdentityNodes")
            .HasKey(row => row.StorageId);

        nodes
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        nodes
            .Property(row => row.Kind)
            .HasConversion<byte>();

        nodes
            .Property(row => row.Id)
            .HasConversion(value => value.Value, value => new JoinedIdentityId(value))
            .ValueGeneratedNever();

        var edges = model.Entity<JoinedIdentityEdge>();
        edges
            .ToTable("JoinedIdentityEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edges
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        edges
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        var key = GraphKey.Components(
            (JoinedIdentityKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new JoinedIdentityKey(parts.Kind, parts.Id));

        model.HasGraph<JoinedIdentityGraph>(graph =>
        {
            graph
                .HasIdentity("providers.joined-identity")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Nodes<JoinedIdentityNode>(node => node.HasNodeKey(
                key,
                row => new
                {
                    row.Kind,
                    row.Id,
                }));

            graph.Edges<JoinedIdentityEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }
}
