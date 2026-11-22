namespace Doka.Graph.Consumer.Tests;

/// <summary>Maps a simple directed relationship with independent typed creation data through public APIs.</summary>
public sealed class PublicSimpleReplacementContext
    : DbContext
{
    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="options">The Host-owned native context options.</param>
    public PublicSimpleReplacementContext(
        DbContextOptions<PublicSimpleReplacementContext> options
    )
        : base(options) { }

    /// <summary>Gets the explicit replacement-payload role.</summary>
    public static GraphData<SimpleReplacementData> EdgeData { get; } = new("replacement.edge-data");

    /// <summary>Gets the original participating nodes.</summary>
    public DbSet<SimpleReplacementNode> Nodes => Set<SimpleReplacementNode>();

    /// <summary>Gets original simple relationships, independently of their maintained adjacency.</summary>
    public DbSet<SimpleReplacementEdge> Edges => Set<SimpleReplacementEdge>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var nodes = modelBuilder.Entity<SimpleReplacementNode>();
        nodes
            .ToTable("ReplacementNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        nodes
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edges = modelBuilder.Entity<SimpleReplacementEdge>();
        edges
            .ToTable("ReplacementEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Source,
                row.Target,
            });

        edges
            .Property(row => row.Source)
            .ValueGeneratedNever();

        edges
            .Property(row => row.Target)
            .ValueGeneratedNever();

        edges
            .Property(row => row.Label)
            .HasMaxLength(120)
            .HasDefaultValue("destination-default");

        edges
            .HasOne<SimpleReplacementNode>()
            .WithMany()
            .HasForeignKey(row => row.Source)
            .OnDelete(DeleteBehavior.Restrict);

        edges
            .HasOne<SimpleReplacementNode>()
            .WithMany()
            .HasForeignKey(row => row.Target)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.HasGraph<PublicSimpleReplacementGraph>(graph =>
        {
            graph
                .HasIdentity("consumer.simple-replacement")
                .FixedInstance(7L)
                .IsDirected();

            graph.Nodes<SimpleReplacementNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<SimpleReplacementEdge>(edge => edge
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .HasData(EdgeData, data => data.Map(value => value.Label, row => row.Label)));

            graph.Adjacency(storage => storage.ToTables("ReplacementAdjacency"));
        });
    }
}

/// <summary>Uses endpoint-based simple-edge identity rather than independent named relationships.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PublicSimpleReplacementGraph : GraphAccess<long, long> { }

/// <summary>Declares the replacement's explicitly supplied creation data.</summary>
/// <param name="Label">The mapped relationship description.</param>
public sealed record SimpleReplacementData(string Label);

/// <summary>Stores one complete participating node identity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class SimpleReplacementNode
{
    /// <summary>Gets or sets the original node key.</summary>
    public long Id { get; set; }
}

/// <summary>Stores a simple relationship and its ordinary Host payload.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class SimpleReplacementEdge
{
    /// <summary>Gets or sets the complete source node key.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the complete target node key.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets original relationship data, with a database default for plain creation.</summary>
    public string Label { get; set; } = string.Empty;
}
