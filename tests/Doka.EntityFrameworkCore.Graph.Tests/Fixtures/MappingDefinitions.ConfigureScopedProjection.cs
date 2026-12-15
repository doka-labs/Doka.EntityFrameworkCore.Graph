namespace Doka.EntityFrameworkCore.Graph.Tests;

public static partial class MappingDefinitions
{
    public static void ConfigureScopedProjection(
        ModelBuilder model,
        string variant
    )
    {
        model
            .Entity<BasicScope>()
            .ToTable("ProjectionScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ProjectionParticipation>()
            .ToTable("ProjectionParticipations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProjectionTarget>()
            .ToTable("ProjectionTargets")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        if (variant == "missing")
        {
            model
                .Entity<ProjectionParticipation>()
                .HasOne(row => row.Entity)
                .WithMany()
                .HasForeignKey(row => row.TargetId)
                .OnDelete(DeleteBehavior.Restrict);
        }
        else if (variant == "wrong")
        {
            model
                .Entity<ProjectionParticipation>()
                .HasOne(row => row.Entity)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.OtherGraphId,
                    row.TargetId,
                })
                .HasPrincipalKey(row => new
                {
                    row.PartitionId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }
        else
        {
            model
                .Entity<ProjectionParticipation>()
                .HasOne(row => row.Entity)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.GraphId,
                    row.TargetId,
                })
                .HasPrincipalKey(row => new
                {
                    row.PartitionId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }

        model.HasGraph<ProjectionGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<ProjectionParticipation>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row.Entity));

            graph.HostNodes<ProjectionTarget>(node => node
                .HasGraphKey(row => row.PartitionId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Id > 100));
        });
    }

    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    public static void ConfigureShadowComponents(
        ModelBuilder model,
        bool mistypedPart = false,
        bool wrongMappedType = false
    )
    {
        ConfigureScim(model);
        model
            .Entity<ShadowComponentWindow>()
            .ToTable("ShadowComponentWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var nodeKey = GraphKey.Components(
            (ResourceKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<ShadowComponentGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceScope>(instance => instance.HasGraphKey(
                scope,
                row => new
                {
                    row.TenantId,
                    row.SourceId,
                }));

            graph.Nodes<ResourceRow>(node =>
            {
                node.HasGraphKey(
                    scope,
                    row => new
                    {
                        TenantId = EF.Property<Guid>(row, "ShadowTenant"),
                        SourceId = EF.Property<Guid>(row, "ShadowSource"),
                    });

                if (mistypedPart)
                {
                    node.HasNodeKey(
                        nodeKey,
                        row => new
                        {
                            Kind = EF.Property<byte>(row, "ShadowKnd"),
                            LocalId = EF.Property<long>(row, "ShadowLocalId"),
                        });
                }
                else
                {
                    node.HasNodeKey(
                        nodeKey,
                        row => new
                        {
                            Kind = EF.Property<byte>(row, "ShadowKind"),
                            LocalId = EF.Property<long>(row, "ShadowLocalId"),
                        });
                }

                node.Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ShadowComponentWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                TenantId = EF.Property<Guid>(row, "ShadowTenant"),
                                SourceId = EF.Property<Guid>(row, "ShadowSource"),
                            })
                        .HasNodeKey(
                            nodeKey,
                            row => new
                            {
                                Kind = EF.Property<byte>(row, "ShadowKind"),
                                LocalId = EF.Property<long>(row, "ShadowLocalId"),
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc)));
            });

            graph.Edges<MembershipRow>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        TenantId = EF.Property<Guid>(row, "ShadowTenant"),
                        SourceId = EF.Property<Guid>(row, "ShadowSource"),
                    })
                .HasEdgeKey(row => row.Id)
                .HasSource(
                    nodeKey,
                    row => new
                    {
                        Kind = EF.Property<byte>(row, "ShadowFromKind"),
                        LocalId = EF.Property<long>(row, "ShadowFromLocalId"),
                    })
                .HasTarget(
                    nodeKey,
                    row => new
                    {
                        Kind = EF.Property<byte>(row, "ShadowToKind"),
                        LocalId = EF.Property<long>(row, "ShadowToLocalId"),
                    }));
        });

        ConfigureShadowComponentProperties(model, wrongMappedType);
    }

    private static void ConfigureShadowComponentProperties(
        ModelBuilder model,
        bool wrongMappedType
    )
    {
        model
            .Entity<ResourceRow>()
            .Property<Guid>("ShadowTenant");

        model
            .Entity<ResourceRow>()
            .Property<Guid>("ShadowSource");

        if (wrongMappedType)
        {
            model
                .Entity<ResourceRow>()
                .Property<long>("ShadowKind");
        }
        else
        {
            model
                .Entity<ResourceRow>()
                .Property<byte>("ShadowKind");
        }

        model
            .Entity<ResourceRow>()
            .Property<long>("ShadowLocalId");

        model
            .Entity<MembershipRow>()
            .Property<Guid>("ShadowTenant");

        model
            .Entity<MembershipRow>()
            .Property<Guid>("ShadowSource");

        model
            .Entity<MembershipRow>()
            .Property<byte>("ShadowFromKind");

        model
            .Entity<MembershipRow>()
            .Property<long>("ShadowFromLocalId");

        model
            .Entity<MembershipRow>()
            .Property<byte>("ShadowToKind");

        model
            .Entity<MembershipRow>()
            .Property<long>("ShadowToLocalId");

        model
            .Entity<ShadowComponentWindow>()
            .Property<Guid>("ShadowTenant");

        model
            .Entity<ShadowComponentWindow>()
            .Property<Guid>("ShadowSource");

        model
            .Entity<ShadowComponentWindow>()
            .Property<byte>("ShadowKind");

        model
            .Entity<ShadowComponentWindow>()
            .Property<long>("ShadowLocalId");
    }

    public static void ConfigureAll(
        ModelBuilder model
    )
    {
        ConfigureFamily(model);
        ConfigureScim(model);
        ConfigureRoutes(model);
        ConfigureBasicHost(model);
        model.HasGraph<MixedGraph>(graph =>
        {
            graph
                .IsMixed()
                .AllowSelfEdges();

            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<BasicNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<BasicEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasKind(row => row.Kind));
        });

        ConfigureShadow(model);
        ConfigureFixed(model);
    }

    public static void ConfigureBasicHost(
        ModelBuilder model
    )
    {
        model
            .Entity<BasicScope>()
            .ToTable("BasicScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BasicScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BasicNode>()
            .ToTable("BasicNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BasicNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BasicEdge>()
            .ToTable("BasicEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BasicEdge>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<BasicEdge>()
            .Property(row => row.Note)
            .HasMaxLength(200);
    }

    public static void ConfigureBasic(
        ModelBuilder model
    )
    {
        ConfigureBasicHost(model);
        DeclareBasic(model);
    }

    public static void DeclareBasic(
        ModelBuilder model
    ) => model.HasGraph<BasicGraph>(graph =>
    {
        graph
            .HasIdentity("basic")
            .IsDirected();

        graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
        graph.Nodes<BasicNode>(node => node
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .DefaultOrder(order => order.Ascending(row => row.Rank)));

        graph.Edges<BasicEdge>(edge => edge
            .HasGraphKey(row => row.GraphId)
            .HasSource(row => row.FromId)
            .HasTarget(row => row.ToId));
    });
}
