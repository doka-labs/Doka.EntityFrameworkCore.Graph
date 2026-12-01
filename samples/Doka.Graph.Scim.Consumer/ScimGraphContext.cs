namespace Doka.Graph.Scim.Consumer;

/// <summary>Maps existing Host data and graph roles using only public EF and Graph APIs.</summary>
public sealed class ScimGraphContext : DbContext
{
    // WHY: EF gives SQL Server string keys a case-insensitive key comparer, while Latin1_General_100_BIN2 compares
    // case-sensitively and ignores trailing spaces (measured on SQL Server 2025). Tracked identities must follow the
    // column's actual equality, or two distinct native resources collide in the change tracker.
    private static readonly ValueComparer<string> s_sqlServerBinaryIdentity = new(
        (left, right) => string.Equals(left!.TrimEnd(' '), right!.TrimEnd(' '), StringComparison.Ordinal),
        value => StringComparer.Ordinal.GetHashCode(value.TrimEnd(' ')),
        value => value);

    /// <summary>Initializes the SCIM Host with caller-configured provider and Graph services.</summary>
    /// <param name="options">The configured options borrowed by this context.</param>
    public ScimGraphContext(
        DbContextOptions<ScimGraphContext> options
    )
        : base(options) { }

    /// <summary>Gets the authoritative resource query.</summary>
    public DbSet<ScimResource> Resources => Set<ScimResource>();

    /// <summary>Gets the authoritative directory query.</summary>
    public DbSet<ScimDirectory> Directories => Set<ScimDirectory>();

    /// <summary>Gets the stored direct memberships.</summary>
    public DbSet<ScimMembership> Memberships => Set<ScimMembership>();

    /// <summary>Gets the Host-owned representation-change journal.</summary>
    public DbSet<ScimMembershipJournal> Journal => Set<ScimMembershipJournal>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        var mysql = Database.ProviderName == "Doka.EntityFrameworkCore.MySql";
        var identityCollation = Database.ProviderName switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
            "Microsoft.EntityFrameworkCore.Sqlite" => "BINARY",
            "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",

            // WHY: The shared Doka adapter targets both engines; their native no-pad binary names differ.
            _ => Database.IsMariaDb()
                ? "utf8mb4_nopad_bin"
                : "utf8mb4_0900_bin",
        };

        var guidCollation = mysql
            ? "ascii_bin"
            : identityCollation;

        var sqlServer = Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

        var directories = ConfigureDirectories(modelBuilder, guidCollation, identityCollation);
        var resources = ConfigureResources(modelBuilder, guidCollation, identityCollation, mysql, sqlServer);
        var memberships = ConfigureMemberships(modelBuilder, guidCollation, identityCollation, sqlServer);
        var journal = ConfigureJournal(modelBuilder, guidCollation, identityCollation);

        if (mysql)
        {
            // WHY: Storage engines are a MySQL/MariaDB Host fact, not a portable graph role.
            directories.UseStorageEngine("InnoDB");
            resources.UseStorageEngine("InnoDB");
            memberships.UseStorageEngine("InnoDB");
            journal.UseStorageEngine("InnoDB");
        }

        modelBuilder.HasGraph<ScimMembershipGraph>(ConfigureGraph);
    }

    private static EntityTypeBuilder<ScimDirectory> ConfigureDirectories(
        ModelBuilder modelBuilder,
        string guidCollation,
        string identityCollation
    )
    {
        var directories = modelBuilder.Entity<ScimDirectory>();
        directories
            .ToTable("Directories")
            .HasKey(row => row.Id);

        directories
            .Property(row => row.Id)
            .HasConversion<string>()
            .HasMaxLength(36)
            .UseCollation(guidCollation);

        directories
            .Property(row => row.Tenant)
            .HasMaxLength(80)
            .UseCollation(identityCollation);

        directories
            .Property(row => row.Source)
            .HasMaxLength(80)
            .UseCollation(identityCollation);

        directories
            .HasIndex(row => new
            {
                row.Tenant,
                row.Source,
            })
            .IsUnique();

        return directories;
    }

    private static EntityTypeBuilder<ScimResource> ConfigureResources(
        ModelBuilder modelBuilder,
        string guidCollation,
        string identityCollation,
        bool mysql,
        bool sqlServer
    )
    {
        var resources = modelBuilder.Entity<ScimResource>();
        resources
            .ToTable("Resources")
            .HasKey(row => row.StorageId);

        resources
            .Property(row => row.DirectoryId)
            .HasConversion<string>()
            .HasMaxLength(36)
            .UseCollation(guidCollation);

        resources
            .Property(row => row.Id)
            .IsRequired()
            .HasMaxLength(120)
            .UseCollation(identityCollation);

        if (sqlServer)
        {
            resources
                .Property(row => row.Id)
                .Metadata
                .SetValueComparer(s_sqlServerBinaryIdentity);
        }

        resources
            .Property(row => row.DisplayName)
            .HasMaxLength(240)
            .UseCollation(
                mysql
                    ? "utf8mb4_unicode_ci"
                    : identityCollation);

        resources
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        resources
            .HasIndex(row => new
            {
                row.DirectoryId,
                row.Id,
            })
            .IsUnique();

        resources
            .HasOne<ScimDirectory>()
            .WithMany()
            .HasForeignKey(row => row.DirectoryId)
            .OnDelete(DeleteBehavior.Restrict);

        return resources;
    }

    private static EntityTypeBuilder<ScimMembership> ConfigureMemberships(
        ModelBuilder modelBuilder,
        string guidCollation,
        string identityCollation,
        bool sqlServer
    )
    {
        var memberships = modelBuilder.Entity<ScimMembership>();
        memberships
            .ToTable("Memberships")
            .HasKey(row => row.StorageId);

        memberships
            .Property(row => row.DirectoryId)
            .HasConversion<string>()
            .HasMaxLength(36)
            .UseCollation(guidCollation);

        memberships
            .Property(row => row.SubjectId)
            .IsRequired()
            .HasMaxLength(120)
            .UseCollation(identityCollation);

        memberships
            .Property(row => row.GroupId)
            .IsRequired()
            .HasMaxLength(120)
            .UseCollation(identityCollation);

        if (sqlServer)
        {
            memberships
                .Property(row => row.SubjectId)
                .Metadata
                .SetValueComparer(s_sqlServerBinaryIdentity);

            memberships
                .Property(row => row.GroupId)
                .Metadata
                .SetValueComparer(s_sqlServerBinaryIdentity);
        }

        return memberships;
    }

    private static EntityTypeBuilder<ScimMembershipJournal> ConfigureJournal(
        ModelBuilder modelBuilder,
        string guidCollation,
        string identityCollation
    )
    {
        var journal = modelBuilder.Entity<ScimMembershipJournal>();
        journal
            .ToTable("MembershipJournal")
            .HasKey(row => row.Id);

        journal
            .Property(row => row.OperationId)
            .HasConversion<string>()
            .HasMaxLength(36)
            .UseCollation(guidCollation);

        journal
            .Property(row => row.DirectoryId)
            .HasConversion<string>()
            .HasMaxLength(36)
            .UseCollation(guidCollation);

        journal
            .Property(row => row.ResourceId)
            .HasMaxLength(120)
            .UseCollation(identityCollation);

        return journal;
    }

    private static void ConfigureGraph(
        GraphModelBuilder<ScimMembershipGraph> graph
    )
    {
        var key = GraphKey.Components(
            (ScimResourceKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new ScimResourceKey(parts.Kind, parts.Id));

        graph
            .HasIdentity("scim.directory.membership")
            .IsDirected()
            .AllowSelfEdges();

        graph.Instances<ScimDirectory>(source => source
            .HasGraphKey(row => row.Id)
            .WhereSource(row => row.IsActive));

        graph.HostNodes<ScimResource>(source => source
            .HasGraphKey(row => row.DirectoryId)
            .HasNodeKey(
                key,
                row => new
                {
                    row.Kind,
                    row.Id,
                })
            .HasEntity(row => row)
            .PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("ResourceProofs")));

        graph.Edges<ScimMembership>(source => source
            .HasGraphKey(row => row.DirectoryId)
            .HasSource(
                key,
                row => new
                {
                    Kind = row.SubjectKind,
                    Id = row.SubjectId,
                })
            .HasTarget(
                key,
                row => new
                {
                    Kind = ScimResourceKinds.Group,
                    Id = row.GroupId,
                })
            .PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("MembershipProofs")));

        graph.PrivateInstanceProofs(proof => proof
            .Version()
            .Incarnation()
            .ToTable("DirectoryProofs"));

        graph.Adjacency(storage => storage
            .ToTables("MembershipAdj")
            .CompactNodeReferences());
    }
}
