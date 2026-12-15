namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Declares the fixed physical roots and leaves all filter semantics to ordinary EF.</summary>
public sealed class WriterReadBasisContext : DbContext
{
    internal const string NamedNodeEntityName = "WriterRead.NamedNode";
    private readonly List<NativeCommandObservation> _nativeCommands = [];
    private readonly Lock _nativeGate = new();
    private int _nativeOpenReaders;

    /// <summary>Creates a context with immutable filter topology and runtime tenants outside the model key.</summary>
    public WriterReadBasisContext(
        DbContextOptions<WriterReadBasisContext> options,
        WriterReadFilterProfile filters
    ) : base(options)
    {
        FilterProfile = filters;
    }

    /// <summary>Gets the immutable filter topology used by the model cache factory.</summary>
    public WriterReadFilterProfile FilterProfile { get; }

    /// <summary>Gets or sets the tenant for the next ordinary EF execution.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets the real typed flat node root.</summary>
    public DbSet<WriterReadNode> Nodes => Set<WriterReadNode>();

    /// <summary>Gets the independent rule root with its own normal named filters.</summary>
    public DbSet<WriterReadRule> Rules => Set<WriterReadRule>();

    /// <summary>Gets real host edges with long physical endpoint FKs.</summary>
    public DbSet<WriterReadEdge> Edges => Set<WriterReadEdge>();

    /// <summary>Gets independent host sentinels and barrier rows without graph filters.</summary>
    public DbSet<WriterReadSentinel> Sentinels => Set<WriterReadSentinel>();

    /// <summary>Gets the runtime server-owned gate, which is independent of the EF model and query cache.</summary>
    internal SemaphoreSlim? NativeLockObservationGate { get; init; }

    /// <summary>Gets the actual currently open readers owned by these direct ADO controls.</summary>
    internal int NativeOpenReaders => Volatile.Read(ref _nativeOpenReaders);

    internal IReadOnlyList<NativeCommandObservation> NativeCommands
    {
        get
        {
            lock (_nativeGate)
            {
                return _nativeCommands.ToArray();
            }
        }
    }

    /// <summary>Gets the separately named root without a DbSet property that could discover an ordinary root.</summary>
    public DbSet<WriterReadNamedNode> NamedNodes() => Set<WriterReadNamedNode>(NamedNodeEntityName);

    internal void NativeReaderOpened() => Interlocked.Increment(ref _nativeOpenReaders);
    internal void NativeReaderClosed() => Interlocked.Decrement(ref _nativeOpenReaders);

    /// <summary>Records direct controls separately because raw ADO commands do not enter EF interceptors.</summary>
    internal void RecordNative(
        DbCommand command,
        string kind
    )
    {
        var parameters = command
            .Parameters
            .Cast<DbParameter>()
            .Select(parameter => new NativeParameterObservation(
                parameter.ParameterName,
                parameter.DbType,
                parameter is MySqlParameter native
                    ? native.MySqlDbType.ToString()
                    : parameter.DbType.ToString(),
                parameter.Size,
                parameter.Precision,
                parameter.Scale,
                true switch
                {
                    _ when parameter.Value is DBNull => null,
                    _ when parameter.Value is byte[] bytes => bytes.ToArray(),
                    _ => parameter.Value,
                }))
            .ToArray();

        lock (_nativeGate)
        {
            _nativeCommands.Add(
                new NativeCommandObservation(
                    kind,
                    GraphStatementText.WithoutSortSetting(command.CommandText),
                    parameters,
                    command.Transaction is not null,
                    NativeOpenReaders));
        }
    }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var node = ConfigureNodes(modelBuilder);
        ConfigureNamedNodes(modelBuilder);
        ConfigureRules(modelBuilder);
        ConfigureEdges(modelBuilder);
        ConfigureSentinels(modelBuilder);
        ConfigureRuleEligibility(node);
    }

    private EntityTypeBuilder<WriterReadNode> ConfigureNodes(
        ModelBuilder modelBuilder
    )
    {
        var node = modelBuilder.Entity<WriterReadNode>();
        node
            .ToTable("WriterNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        node
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        node
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        node
            .Property(row => row.Payload)
            .HasMaxLength(512);

        node.HasAlternateKey(row => new
        {
            row.GraphId,
            row.StorageId,
        });

        node
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        node.HasQueryFilter("SoftDelete", row => !row.Deleted);

        return node;
    }

    private void ConfigureNamedNodes(
        ModelBuilder modelBuilder
    )
    {
        var named = modelBuilder.SharedTypeEntity<WriterReadNamedNode>(NamedNodeEntityName);
        named
            .ToTable("WriterNamedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        named
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        named
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        named
            .Property(row => row.Payload)
            .HasMaxLength(512);

        named
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        named.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        named.HasQueryFilter("SoftDelete", row => !row.Deleted);
    }

    private void ConfigureRules(
        ModelBuilder modelBuilder
    )
    {
        var rule = modelBuilder.Entity<WriterReadRule>();
        rule
            .ToTable("WriterRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        rule
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        rule
            .Property(row => row.Payload)
            .HasMaxLength(512);

        rule.HasIndex(row => new
        {
            row.GraphId,
            row.NodeStorageId,
        });

        rule
            .HasOne(row => row.Node)
            .WithMany(row => row.Rules)
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.NodeStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        rule.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        rule.HasQueryFilter("SoftDelete", row => !row.Deleted);
    }

    private void ConfigureEdges(
        ModelBuilder modelBuilder
    )
    {
        var edge = modelBuilder.Entity<WriterReadEdge>();
        edge
            .ToTable("WriterEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        edge
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        edge
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        edge
            .Property(row => row.Payload)
            .HasMaxLength(512);

        edge
            .HasIndex(row => new
            {
                row.GraphId,
                row.PublicId,
            })
            .IsUnique();

        edge
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.FromStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.ToStorageId,
            })
            .HasPrincipalKey(row => new
            {
                row.GraphId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
        edge.HasQueryFilter("SoftDelete", row => !row.Deleted);
    }

    private static void ConfigureSentinels(
        ModelBuilder modelBuilder
    )
    {
        var sentinel = modelBuilder.Entity<WriterReadSentinel>();
        sentinel
            .ToTable("WriterSentinels")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        sentinel
            .Property(row => row.Id)
            .ValueGeneratedNever();

        sentinel
            .Property(row => row.Value)
            .HasMaxLength(256);
    }

    private void ConfigureRuleEligibility(
        EntityTypeBuilder<WriterReadNode> node
    )
    {
        // WHY: Only immutable topology changes the model. EF extracts TenantId from the executing context itself.
        if (FilterProfile is WriterReadFilterProfile.GlobalRules)
        {
            node.HasQueryFilter(
                "RuleEligibility",
                row => Rules.Any(ruleRow => ruleRow.GraphId == row.GraphId
                    && ruleRow.NodeStorageId == row.StorageId
                    && ruleRow.Enabled));
        }
        else if (FilterProfile is WriterReadFilterProfile.NavigationRules)
        {
            node.HasQueryFilter("RuleEligibility", row => row.Rules.Any(ruleRow => ruleRow.Enabled));
        }
    }
}
