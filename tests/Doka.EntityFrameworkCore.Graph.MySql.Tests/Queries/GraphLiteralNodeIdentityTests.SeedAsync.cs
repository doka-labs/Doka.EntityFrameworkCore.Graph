namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        var rows = FixtureRows();

        // WHY: These physical Arrange rows precede any independent adjacency coverage.
        // Selected ordinary Host saves require the initialized native coordinator.
        foreach (var rowValue in rows)
        {
            await NativeDatabase.InsertMappedFixtureRowAsync(seed, rowValue, cancellationToken);
        }
    }

    private static object[] FixtureRows()
    {
        return
        [
            new LiteralScope
            {
                Tenant = 7,
                Source = 9,
            },
            new LiteralScope
            {
                Tenant = 8,
                Source = 9,
            },
            new LiteralScope
            {
                Tenant = 7,
                Source = 10,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 3,
                Id = IdFor(99),
                Enabled = false,
            },
            new LiteralUser
            {
                Tenant = 8,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 10,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            },
            new LiteralUserGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromStorageId = 1,
                ToStorageId = 1,
            },
            new LiteralGroupGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromStorageId = 1,
                ToStorageId = 2,
            },
        ];
    }

    private static Guid IdFor(
        int value
    ) => value switch
    {
        42 => new Guid("00000000-0000-0000-0000-000000000042"),
        43 => new Guid("00000000-0000-0000-0000-000000000043"),
        99 => new Guid("00000000-0000-0000-0000-000000000099"),
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static void Configure(
        ModelBuilder model,
        bool installed,
        bool adjacency = false,
        bool converted = false
    )
    {
        Host(model);
        ConfigureMembershipEntities(model);

        if (converted)
        {
            model
                .Entity<LiteralUser>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasMaxLength(36)
                .UseCollation("ascii_bin");

            model
                .Entity<LiteralGroup>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasMaxLength(36)
                .UseCollation("ascii_bin");
        }

        var scope = ScopeShape();
        var node = NodeShape();
        model.HasGraph<LiteralNativeGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row.HasGraphKey(
                scope,
                value => new LiteralScopeKey(value.Tenant, value.Source)));

            graph.HostNodes<LiteralUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(0, value.Id))
                .WhereSource(value => value.Enabled));

            graph.HostNodes<LiteralGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(1, value.Id))
                .WhereSource(value => value.Enabled));

            graph.Edges<LiteralUserGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            graph.Edges<LiteralGroupGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            if (installed)
            {
                graph.UseInstalledWorksets("LiteralWork");
            }

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("LiteralAdj"));
            }
        });
    }

    private static void ConfigureMembershipEntities(
        ModelBuilder model
    )
    {
        model
            .Entity<LiteralGroup>()
            .ToTable("LiteralGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroup>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LiteralUserGroup>()
            .ToTable("LiteralUserGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroupGroup>()
            .ToTable("LiteralGroupGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureRecursive(
        ModelBuilder model
    )
    {
        Host(model);
        model
            .Entity<LiteralUserUser>()
            .ToTable("LiteralUserUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        var scope = ScopeShape();
        var node = NodeShape();
        model.HasGraph<LiteralRecursiveGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row.HasGraphKey(
                scope,
                value => new LiteralScopeKey(value.Tenant, value.Source)));

            graph.HostNodes<LiteralUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(0, value.Id)));

            graph.Edges<LiteralUserUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSource(node, value => new LiteralNodeKey(0, value.FromId))
                .HasTarget(node, value => new LiteralNodeKey(0, value.ToId)));
        });
    }

    private static void Host(
        ModelBuilder model
    )
    {
        model
            .Entity<LiteralScope>()
            .ToTable("LiteralScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
            });

        model
            .Entity<LiteralUser>()
            .ToTable("LiteralUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUser>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();
    }

    private static GraphKeyShape<LiteralScopeKey, LiteralScopeKey> ScopeShape() => GraphKey.Components(
        (LiteralScopeKey key) => new LiteralScopeKey(key.Tenant, key.Source),
        parts => new LiteralScopeKey(parts.Tenant, parts.Source));

    private static GraphKeyShape<LiteralNodeKey, LiteralNodeKey> NodeShape() => GraphKey.Components(
        (LiteralNodeKey key) => new LiteralNodeKey(key.Kind, key.Id),
        parts => new LiteralNodeKey(parts.Kind, parts.Id));

    public readonly record struct ByteKey(
        byte Kind,
        byte Id
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteGraph : GraphAccess<long, ByteKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteUser : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteGroup : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteEdge : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte FromId { get; set; }
        public byte ToId { get; set; }
    }

    public readonly record struct LiteralScopeKey(
        long Tenant,
        long Source
    );

    public readonly record struct LiteralNodeKey(
        byte Kind,
        Guid Id
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralNativeGraph : GraphAccess<LiteralScopeKey, LiteralNodeKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralRecursiveGraph : GraphAccess<LiteralScopeKey, LiteralNodeKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralScope
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUser : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }
}
