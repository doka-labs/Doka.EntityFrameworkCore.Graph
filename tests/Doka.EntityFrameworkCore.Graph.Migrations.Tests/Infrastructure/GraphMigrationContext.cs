namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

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
        var instances = ConfigureInstances(modelBuilder);
        var nodes = ConfigureNodes(modelBuilder);
        var edges = ConfigureEdges(modelBuilder);

        if (Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: Native adjacency witnesses require an explicitly qualified transactional principal engine.
            // Preserve that physical host contract in every historical model, not only after Graph is enabled.
            instances.UseStorageEngine("InnoDB");
            nodes.UseStorageEngine("InnoDB");
            edges.UseStorageEngine("InnoDB");
        }

        if (Stage is GraphMigrationStage.JournalHost
            or GraphMigrationStage.PreferredJournal
            or GraphMigrationStage.LegacyJournal
            or GraphMigrationStage.Journal
            or GraphMigrationStage.RenamedJournal)
        {
            ConfigureJournal(modelBuilder);

            return;
        }

        if (Stage is GraphMigrationStage.PreparedParents
            or GraphMigrationStage.CurrentOnPreparedParents
            or GraphMigrationStage.RetiredToPreparedParents
            or GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents)
        {
            ConfigureHostParentKeys(nodes, edges);
        }

        if (Stage is not (GraphMigrationStage.Current
            or GraphMigrationStage.CurrentOnPreparedParents
            or GraphMigrationStage.CurrentWithoutAdjacencyOnPreparedParents))
        {
            return;
        }

        ConfigureGraph(modelBuilder);
    }

    private static EntityTypeBuilder<GraphMigrationInstance> ConfigureInstances(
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

        return instances;
    }

    private static EntityTypeBuilder<GraphMigrationNode> ConfigureNodes(
        ModelBuilder modelBuilder
    )
    {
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

        return nodes;
    }

    private static EntityTypeBuilder<GraphMigrationEdge> ConfigureEdges(
        ModelBuilder modelBuilder
    )
    {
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

        return edges;
    }

    private static void ConfigureHostParentKeys(
        EntityTypeBuilder<GraphMigrationNode> nodes,
        EntityTypeBuilder<GraphMigrationEdge> edges
    )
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

    private void ConfigureGraph(
        ModelBuilder modelBuilder
    )
    {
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

    private void ConfigureJournal(
        ModelBuilder modelBuilder
    )
    {
        modelBuilder
            .Entity<GraphMigrationNode>()
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        modelBuilder
            .Entity<GraphMigrationEdge>()
            .HasKey(row => new
            {
                row.GraphId,
                row.Source,
                row.Target,
            });

        if (Stage is GraphMigrationStage.RenamedJournal)
        {
            modelBuilder
                .Entity<GraphMigrationEdge>()
                .Property(row => row.Target)
                .HasColumnName("MemberId");
        }

        modelBuilder.HasGraph<JournalMigrationAccess>(graph =>
        {
            graph
                .HasIdentity("migration.journal")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<GraphMigrationInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<GraphMigrationNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<GraphMigrationEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            if (Stage is GraphMigrationStage.LegacyJournal)
            {
                // WHY: Freeze the historical snapshot without depending on the current journal writer.
                modelBuilder.HasAnnotation("Doka:Graph:MariaDbJournalOwner", "migration.journal");
                modelBuilder.HasAnnotation(
                    "Doka:Graph:MariaDbJournal",
                    "MigrationInstances|Id|MigrationNodes|GraphId|Id|MigrationEdges|GraphId|Source|Target");
            }
            else if (Stage is GraphMigrationStage.PreferredJournal)
            {
                graph.PreferChangeJournal();
            }
            else if (Stage is not GraphMigrationStage.JournalHost)
            {
                graph.UseMariaDbChangeJournal();
            }
        });
    }
}
