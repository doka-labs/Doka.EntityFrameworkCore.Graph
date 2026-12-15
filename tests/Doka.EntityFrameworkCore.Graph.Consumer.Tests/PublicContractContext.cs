namespace Doka.Graph.Consumer.Tests;

/// <summary>Declares an independent consumer model through public EF and Graph contracts.</summary>
public sealed class PublicContractContext : DbContext
{
    public PublicContractContext(
        DbContextOptions<PublicContractContext> options
    ) : base(options) { }

    /// <summary>Gets the explicitly mapped edge creation and update role.</summary>
    public static GraphData<ContractData> EdgeData { get; } = new("consumer.edge-data");

    /// <summary>Gets graph-owned node participation.</summary>
    public DbSet<ContractNode> Nodes => Set<ContractNode>();

    /// <summary>Gets the Host's original edge table.</summary>
    public DbSet<ContractEdge> Edges => Set<ContractEdge>();

    /// <summary>Gets independent Host rows used as native bulk input.</summary>
    public DbSet<ContractInput> Inputs => Set<ContractInput>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ConfigureNodes(modelBuilder);
        ConfigureEdges(modelBuilder);
        ConfigureInputs(modelBuilder);
        ConfigureGraph(modelBuilder);
    }

    private static void ConfigureNodes(
        ModelBuilder model
    )
    {
        model
            .Entity<ContractNode>()
            .ToTable("ConsumerNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ContractNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static void ConfigureEdges(
        ModelBuilder model
    )
    {
        var edges = model.Entity<ContractEdge>();
        edges
            .ToTable("ConsumerEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Key)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("ascii_bin")
            .HasDefaultValueSql("(uuid())")
            .ValueGeneratedOnAdd();

        edges
            .HasIndex(row => row.Key)
            .IsUnique();

        edges
            .Property(row => row.Label)
            .HasMaxLength(120)
            .HasDefaultValue("default");

        edges
            .Property(row => row.Weight)
            .HasDefaultValue(0);
    }

    private void ConfigureInputs(
        ModelBuilder model
    )
    {
        var inputs = model.Entity<ContractInput>();
        inputs
            .ToTable("ConsumerInputs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        inputs
            .Property(row => row.Key)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("ascii_bin")
            .ValueGeneratedNever();

        inputs
            .Property(row => row.Label)
            .HasMaxLength(120);

        inputs
            .Property(row => row.Correlation)
            .HasMaxLength(120)
            .UseCollation(
                Database.IsMariaDb()
                    ? "utf8mb4_nopad_bin"
                    : "utf8mb4_0900_bin");
    }

    private static void ConfigureGraph(
        ModelBuilder model
    )
    {
        model.HasGraph<PublicContractGraph>(graph =>
        {
            graph
                .HasIdentity("consumer.contract")
                .FixedInstance(7L)
                .IsDirected()
                .IsMultigraph();

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("ConsumerGraphProofs"));

            graph.Nodes<ContractNode>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ConsumerNodeProofs")));

            graph.Edges<ContractEdge>(edge => edge
                .HasEdgeKey(row => row.Key)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .HasData(
                    EdgeData,
                    data => data
                        .Map(value => value.Label, row => row.Label)
                        .Map(value => value.Weight, row => row.Weight))
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ConsumerEdgeProofs")));

            graph.Adjacency(storage => storage
                .ToTables("ConsumerAdjacency")
                .CompactNodeReferences());
        });
    }
}
