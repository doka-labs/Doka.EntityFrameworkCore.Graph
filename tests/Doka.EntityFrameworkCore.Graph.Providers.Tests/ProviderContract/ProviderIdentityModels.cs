namespace Doka.Graph.Providers.Tests;

internal readonly record struct JoinedIdentityId(Guid Value);

internal readonly record struct JoinedIdentityKey(
    JoinedIdentityKind Kind,
    JoinedIdentityId Id
);

internal enum JoinedIdentityKind : byte
{
    User,
    Group,
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class JoinedIdentityGraph : GraphAccess<long, JoinedIdentityKey, long>;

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class JoinedIdentityNode
{
    public long StorageId { get; set; }
    public JoinedIdentityKind Kind { get; set; }
    public JoinedIdentityId Id { get; set; }

    internal static JoinedIdentityNode Create(
        long storage,
        JoinedIdentityKey key
    ) => new()
    {
        StorageId = storage,
        Kind = key.Kind,
        Id = key.Id,
    };
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class JoinedIdentityEdge
{
    public long Id { get; set; }
    public long FromStorageId { get; set; }
    public long ToStorageId { get; set; }
    public JoinedIdentityNode From { get; set; } = null!;
    public JoinedIdentityNode To { get; set; } = null!;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class FieldIdentityGraph : GraphAccess<long, long, long>;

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ShadowIdentityNode
{
    public long StorageId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class FieldIdentityNode
{
    private long _identity;

    private FieldIdentityNode() { }

    internal FieldIdentityNode(
        long storageId,
        long identity
    )
    {
        StorageId = storageId;
        _identity = identity;
    }

    public long StorageId { get; private set; }

    internal long ReadIdentity() => _identity;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class FieldIdentityEdge
{
    public long Id { get; set; }
    public long From { get; set; }
    public long To { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SeekIdentityGraph : GraphAccess<long, long, long>;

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SeekIdentityNode
{
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SeekIdentityEdge<TLocator>
    where TLocator : notnull
{
    public TLocator StorageId { get; set; } = default!;
    public long Id { get; set; }
    public long From { get; set; }
    public long To { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CollatedIdentityGraph : GraphAccess<long, string, long>;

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CollatedIdentityNode
{
    public string Id { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CollatedIdentityEdge
{
    public long Id { get; set; }
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}

internal static class IdentityNativeCollation
{
    // WHY: These are explicit native comparison profiles. The SQL Server name describes
    // its Unicode binary comparison and does not select a Latin1 storage encoding.
    internal static string For(
        string? provider
    ) => provider switch
    {
        "Microsoft.EntityFrameworkCore.Sqlite" => "NOCASE",
        "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
        "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",
        _ => throw new InvalidOperationException("The identity contract needs an actual selected native provider."),
    };
}

/// <summary>Observes real native continuation commands without instrumenting product code.</summary>
internal sealed class IdentitySeekProbe : DbCommandInterceptor
{
    private int _seekCommands;
    internal int SeekCommands => Volatile.Read(ref _seekCommands);
    internal void Reset() => Interlocked.Exchange(ref _seekCommands, 0);

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Observe(command);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>>
        ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
    {
        Observe(command);

        return ValueTask.FromResult(result);
    }

    private void Observe(
        DbCommand command
    )
    {
        if (command.CommandText.Contains("dg_seek_", StringComparison.Ordinal)
            && command.CommandText.Contains("SeekEdges", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _seekCommands);
        }
    }
}
