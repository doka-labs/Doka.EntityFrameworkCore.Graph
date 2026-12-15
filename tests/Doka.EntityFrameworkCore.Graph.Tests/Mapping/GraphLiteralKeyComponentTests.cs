namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    // WHY: The members define the enum's value domain; Graph validates reconstructed enum values with Enum.IsDefined.
    // ReSharper disable once UnusedMember.Global
    public enum LiteralKind : byte { User, Group }

    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices0 = [0];
    private static readonly int[] s_indices1 = [1];

    private static readonly string[] s_namesGraphAddress0OwnerAddress0OwnerAddress1 =
    [
        "GraphAddress0", "OwnerAddress0", "OwnerAddress1",
    ];

    private static readonly string[] s_namesKind = ["Kind"];

    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    internal static void Configure(
        ModelBuilder model,
        bool adjacency = false,
        bool compactNodes = false,
        bool compactOriginals = false,
        bool shadow = false,
        bool installed = false
    )
    {
        ConfigureLiteralTables(model);
        ConfigureLiteralEdgeReferences(model);

        if (shadow)
        {
            model
                .Entity<LiteralUser>()
                .Ignore(row => row.Id);

            model
                .Entity<LiteralUser>()
                .Property<Guid>("PublicId")
                .IsRequired();
        }

        var scope = GraphKey.Components(
            (LiteralScopeKey key) => new
            {
                key.Tenant,
                key.Source,
            },
            parts => new LiteralScopeKey(parts.Tenant, parts.Source));

        var node = GraphKey.Components(
            (LiteralKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new LiteralKey(parts.Kind, parts.Id));

        model.HasGraph<LiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row.HasGraphKey(
                scope,
                value => new
                {
                    value.Tenant,
                    value.Source,
                }));

            graph.HostNodes<LiteralUser>(row =>
            {
                row.HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    });

                if (shadow)
                {
                    row.HasNodeKey(
                        node,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = EF.Property<Guid>(value, "PublicId"),
                        });
                }
                else
                {
                    row.HasNodeKey(
                        node,
                        value => new
                        {
                            Kind = (byte)0,
                            value.Id,
                        });
                }

                row.WhereSource(value => value.Enabled);
            });

            graph.HostNodes<LiteralGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasNodeKey(
                    node,
                    value => new
                    {
                        Kind = (byte)1,
                        value.Id,
                    })
                .WhereSource(value => value.Enabled));

            graph.Edges<LiteralUserGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            graph.Edges<LiteralGroupGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            if (installed)
            {
                graph.UseInstalledWorksets("LiteralWork");
            }

            if (adjacency)
            {
                graph.Adjacency(storage =>
                {
                    storage.ToTables("LiteralAdj");

                    if (compactNodes)
                    {
                        storage.CompactNodeReferences();
                    }

                    if (compactOriginals)
                    {
                        storage.CompactOriginalReferences();
                    }
                });
            }
        });
    }

    private static void ConfigureLiteralTables(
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
            .Entity<LiteralUser>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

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
    }

    private static void ConfigureLiteralEdgeReferences(
        ModelBuilder model
    )
    {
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

    private static GraphKeyShape<LiteralKey, LiteralParts> PartsShape() => GraphKey.Components(
        (LiteralKey key) => new LiteralParts(key.Kind, key.Id),
        parts => new LiteralKey(parts.Kind, parts.Id));

    public readonly record struct LiteralScopeKey(
        long Tenant,
        long Source
    );

    public readonly record struct LiteralKey(
        byte Kind,
        Guid Id
    );

    public readonly record struct EnumKey(
        LiteralKind Kind,
        Guid Id
    );

    public sealed class EnumGraph : GraphAccess<long, EnumKey>;

    public sealed class ConstructorGraph : GraphAccess<long, ConstructorKey>;

    public sealed class ConstructorKey
    {
        public ConstructorKey(
            byte kind,
            Guid id
        )
        {
            Calls++;
            Kind = kind;
            Id = id;
        }

        public static int Calls { get; set; }
        public byte Kind { get; }
        public Guid Id { get; }
    }

    public sealed class ConstructorParts
    {
        public ConstructorParts(
            Guid id,
            byte kind
        )
        {
            Calls++;
            Id = id;
            Kind = kind;
        }

        public static int Calls { get; set; }
        public Guid Id { get; }
        public byte Kind { get; }
    }

    public sealed record LiteralParts(
        byte Kind,
        Guid Id
    );

    public sealed class LiteralGraph : GraphAccess<LiteralScopeKey, LiteralKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralScope
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUser
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralUser From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroupGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralGroup From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    private sealed class LiteralGetter
    {
        internal int Calls { get; private set; }

        internal byte Kind
        {
            get
            {
                Calls++;
                return 0;
            }
        }

        internal byte Read()
        {
            Calls++;
            return 0;
        }
    }
}
