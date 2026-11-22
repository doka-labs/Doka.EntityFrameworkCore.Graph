namespace Doka.Graph.Consumer.Tests;

/// <summary>Declares an independent consumer model through public EF and Graph contracts.</summary>
public sealed class PublicContractContext : DbContext
{
    public PublicContractContext(
        DbContextOptions<PublicContractContext> options
    )
        : base(options) { }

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
        modelBuilder
            .Entity<ContractNode>()
            .ToTable("ConsumerNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        modelBuilder
            .Entity<ContractNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edges = modelBuilder.Entity<ContractEdge>();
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

        var inputs = modelBuilder.Entity<ContractInput>();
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

        modelBuilder.HasGraph<PublicContractGraph>(graph =>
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

/// <summary>Uses independent logical edge identities with parallel edges permitted.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PublicContractGraph : GraphAccess<long, long, Guid> { }

/// <summary>Defines the explicit creation and mutation payload independent of Host entity shape.</summary>
/// <param name="Label">The mapped description.</param>
/// <param name="Weight">The mapped numeric value.</param>
public sealed record ContractData(
    string Label,
    int Weight
);

/// <summary>Represents graph-owned participation without a required Host entity projection.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ContractNode
{
    /// <summary>Gets or sets the complete node identity.</summary>
    public long Id { get; set; }
}

/// <summary>Keeps physical storage identity separate from the independent logical edge identity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ContractEdge
{
    /// <summary>Gets or sets the native generated physical key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the native default-generated logical edge key.</summary>
    public Guid Key { get; set; }

    /// <summary>Gets or sets the original source.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the original target.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets the mapped description.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the mapped numeric value.</summary>
    public int Weight { get; set; }
}

/// <summary>Supplies a separate qualified EF query without relying on a local query provider.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ContractInput
{
    /// <summary>Gets or sets the input row's stable order identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the caller-supplied named edge identity.</summary>
    public Guid Key { get; set; }

    /// <summary>Gets or sets the requested source.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the requested target.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets explicit creation data.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets explicit creation data.</summary>
    public int Weight { get; set; }

    /// <summary>Gets or sets the exact caller correlation.</summary>
    public string Correlation { get; set; } = string.Empty;
}
