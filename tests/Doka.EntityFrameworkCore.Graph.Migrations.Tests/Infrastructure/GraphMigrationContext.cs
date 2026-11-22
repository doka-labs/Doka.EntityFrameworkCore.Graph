namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Names the host schema before, during, and after an optional graph mapping's lifetime.</summary>
public enum GraphMigrationStage
{
    /// <summary>The populated host schema before Graph owns any additional schema.</summary>
    Baseline,

    /// <summary>The same host schema with graph indexes and optional private storage.</summary>
    Current,

    /// <summary>The preserved host schema after the graph mapping is removed.</summary>
    Retired,

    /// <summary>The host explicitly owns complete parent keys before enabling Graph constraints.</summary>
    PreparedParents,

    /// <summary>Graph reuses previously migrated host-owned complete parent keys.</summary>
    CurrentOnPreparedParents,

    /// <summary>The graph mapping is retired while complete parent keys remain host-owned.</summary>
    RetiredToPreparedParents,

    /// <summary>Graph uses prepared host keys, private proofs and worksets without optional cyclic adjacency.</summary>
    CurrentWithoutAdjacencyOnPreparedParents,
}

/// <summary>Maps one stable host shape while optional Graph schema ownership changes.</summary>
public sealed class GraphMigrationContext : DbContext
{
    /// <summary>The host-owned complete node-address key, independent of Graph-generated names.</summary>
    public const string NodeParentKeyName = "HostMigrationNodeGraphIdentity";

    /// <summary>The host-owned complete edge-address key, independent of Graph-generated names.</summary>
    public const string EdgeParentKeyName = "HostMigrationEdgeGraphIdentity";

    /// <summary>Creates a context using a historical mapping and actual provider options.</summary>
    /// <param name="options">The actual database provider, extension, and migration assembly.</param>
    /// <param name="stage">The historical mapping used by model caching and scaffolding.</param>
    public GraphMigrationContext(
        DbContextOptions<GraphMigrationContext> options,
        GraphMigrationStage stage
    ) : base(options)
    {
        Stage = stage;
    }

    /// <summary>Gets the historical model identity.</summary>
    public GraphMigrationStage Stage { get; }

    /// <summary>Gets application-owned graph instance rows.</summary>
    public DbSet<GraphMigrationInstance> Instances => Set<GraphMigrationInstance>();

    /// <summary>Gets application-owned node rows.</summary>
    public DbSet<GraphMigrationNode> Nodes => Set<GraphMigrationNode>();

    /// <summary>Gets application-owned edge rows.</summary>
    public DbSet<GraphMigrationEdge> Edges => Set<GraphMigrationEdge>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var instances = modelBuilder.Entity<GraphMigrationInstance>();
        instances
            .ToTable("MigrationInstances")
            .HasKey(row => row.Id);

        instances
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var nodes = modelBuilder.Entity<GraphMigrationNode>();
        nodes
            .ToTable("MigrationNodes")
            .HasKey(row => row.Id);

        nodes
            .Property(row => row.Id)
            .ValueGeneratedNever();

        nodes
            .Property(row => row.Payload)
            .HasMaxLength(120);

        nodes
            .HasIndex(row => row.Payload)
            .HasDatabaseName("HostNodePayloadLookup");

        var edges = modelBuilder.Entity<GraphMigrationEdge>();
        edges
            .ToTable("MigrationEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edges
            .Property(row => row.Payload)
            .HasMaxLength(120);

        edges
            .HasIndex(row => row.Payload)
            .HasDatabaseName("HostEdgePayloadLookup");

        if (Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: Native adjacency witnesses require an explicitly qualified transactional principal engine.
            // Preserve that physical host contract in every historical model, not only after Graph is enabled.
            instances.UseStorageEngine("InnoDB");
            nodes.UseStorageEngine("InnoDB");
            edges.UseStorageEngine("InnoDB");
        }

        if (Stage is GraphMigrationStage.PreparedParents
            or GraphMigrationStage.CurrentOnPreparedParents
            or GraphMigrationStage.RetiredToPreparedParents
            or GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents)
        {
            // WHY: These complete tuples belong to an explicit host migration. Graph subsequently reuses
            // their actual metadata instead of relying on provider-generated Graph constraint names.
            nodes
                .HasAlternateKey(row => new
                {
                    row.GraphId,
                    row.Id,
                })
                .HasName(NodeParentKeyName);

            edges
                .HasAlternateKey(row => new
                {
                    row.GraphId,
                    row.Id,
                })
                .HasName(EdgeParentKeyName);
        }

        if (Stage is not (GraphMigrationStage.Current
            or GraphMigrationStage.CurrentOnPreparedParents
            or GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents))
        {
            return;
        }

        modelBuilder.HasGraph<GraphMigrationAccess>(graph =>
        {
            graph
                .HasIdentity("migration.ownership")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<GraphMigrationInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("MigrationInstanceProofs"));

            graph.Nodes<GraphMigrationNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("MigrationNodeProofs")));

            graph.Edges<GraphMigrationEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("MigrationEdgeProofs")));

            if (Stage is not GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents)
            {
                graph.Adjacency(storage => storage.ToTables("MigrationAdjacency"));
            }

            graph.UseInstalledWorksets("MigrationWork");
        });
    }
}

/// <summary>Preserves the graph's typed identity through generated snapshots.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationAccess : GraphAccess<long, long, long>;

/// <summary>Separates historical Graph models without replacing EF model construction.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => (context.GetType(), ((GraphMigrationContext)context).Stage, designTime);
}

/// <summary>Represents an application-owned graph instance preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationInstance
{
    /// <summary>Gets or sets the stable graph identity.</summary>
    public long Id { get; set; }
}

/// <summary>Represents an application-owned node preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationNode
{
    /// <summary>Gets or sets the application-assigned node identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the owning graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets application data that must survive schema evolution.</summary>
    public string Payload { get; set; } = string.Empty;
}

/// <summary>Represents an application-owned edge preserved across migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationEdge
{
    /// <summary>Gets or sets the application-assigned edge identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the owning graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the source node identity.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the target node identity.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets application data that must survive schema evolution.</summary>
    public string Payload { get; set; } = string.Empty;
}
