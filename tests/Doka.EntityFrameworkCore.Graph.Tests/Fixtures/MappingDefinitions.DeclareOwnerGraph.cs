namespace Doka.EntityFrameworkCore.Graph.Tests;

public static partial class MappingDefinitions
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    private static void DeclareOwnerGraph<TGraph>(
        ModelBuilder model,
        GraphKind kind,
        bool filtered,
        bool graphOwned
    )
        where TGraph : GraphAccess
    {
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

        var edgeKey = GraphKey.Components(
            (SimpleEdgeKey<ResourceKey> key) => new
            {
                Direction = key.First.Kind,
                LastId = key.Second.LocalId,
                RootDirection = key.Kind,
                StartId = key.First.LocalId,
                OtherKind = key.Second.Kind,
            },
            parts => new SimpleEdgeKey<ResourceKey>(
                new ResourceKey(parts.Direction, parts.StartId),
                new ResourceKey(parts.OtherKind, parts.LastId),
                parts.RootDirection));

        Action<GraphWindowRowBuilder<OwnerWindow>> window = row =>
        {
            row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasEdgeKey(
                    edgeKey,
                    value => new
                    {
                        Direction = value.Kind,
                        LastId = value.ToLocalId,
                        RootDirection = value.Direction,
                        StartId = value.FromLocalId,
                        OtherKind = value.TargetKind,
                    })
                .HasWindow(value => value.FromUtc, value => value.UntilUtc);

            if (graphOwned)
            {
                row.GraphOwnedRows();
            }

            if (filtered)
            {
                row.WhereSource(value => value.Participates);
            }
        };

        model.HasGraph<TGraph>(graph =>
        {
            switch (kind)
            {
                case GraphKind.Directed:
                    graph.IsDirected();
                    break;
                case GraphKind.Undirected:
                    graph.IsUndirected();
                    break;
                case GraphKind.Mixed:
                    graph.IsMixed();
                    break;
                default:
                    // WHY: This fixture must select one declared graph kind before configuring its sources.
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "The fixture graph kind is unsupported.");
            }

            graph.Instances<SourceScope>(row => row.HasGraphKey(
                scope,
                value => new
                {
                    value.TenantId,
                    value.SourceId,
                }));

            graph.Nodes<OwnerNode>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasNodeKey(
                    nodeKey,
                    value => new
                    {
                        value.Kind,
                        value.LocalId,
                    }));

            if (kind == GraphKind.Mixed)
            {
                graph.Edges<OwnerMixedEdge>(edge => edge
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.TenantId,
                            row.SourceId,
                        })
                    .HasSource(
                        nodeKey,
                        row => new
                        {
                            Kind = row.FromKind,
                            LocalId = row.FromLocalId,
                        })
                    .HasTarget(
                        nodeKey,
                        row => new
                        {
                            Kind = row.TargetKind,
                            LocalId = row.ToLocalId,
                        })
                    .HasKind(row => row.Direction)
                    .Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals(window)));
            }
            else
            {
                graph.Edges<OwnerFixedEdge>(edge => edge
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.TenantId,
                            row.SourceId,
                        })
                    .HasSource(
                        nodeKey,
                        row => new
                        {
                            Kind = row.FromKind,
                            LocalId = row.FromLocalId,
                        })
                    .HasTarget(
                        nodeKey,
                        row => new
                        {
                            Kind = row.TargetKind,
                            LocalId = row.ToLocalId,
                        })
                    .Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals(window)));
            }
        });
    }

    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    public static void ConfigureJoinedEndpoints(
        ModelBuilder model
    )
    {
        ConfigureJoinedEndpointTables(model);

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var edgeKey = GraphKey.Components(
            (SimpleEdgeKey<Guid> key) => new
            {
                key.First,
                key.Second,
                key.Kind,
            },
            parts => new SimpleEdgeKey<Guid>(parts.First, parts.Second, parts.Kind));

        model.HasGraph<JoinedSimpleGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<SourceScope>(instance => instance.HasGraphKey(
                scope,
                row => new
                {
                    row.TenantId,
                    row.SourceId,
                }));

            graph.Nodes<JoinedNode>(node => node
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(row => row.PublicId));

            graph.Edges<JoinedEdge>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasSourceReference(row => row.Source)
                .HasTargetReference(row => row.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<JoinedWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            edgeKey,
                            row => new
                            {
                                row.First,
                                row.Second,
                                row.Kind,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc)))
                .Durations(
                    new GraphDurations("joined-profile"),
                    duration => duration.Segments<JoinedDuration>(section => section
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            edgeKey,
                            row => new
                            {
                                row.First,
                                row.Second,
                                row.Kind,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                        .HasKind(row => row.SectionKind)
                        .HasBaseDuration(row => row.BaseDuration)
                        .HasLinearOrigin(row => row.OriginUtc)
                        .HasLinearRate(row => row.ChangeTicks, row => row.ElapsedTicks))));
        });

        model.HasGraph<JoinedMultiGraph>(graph =>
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

            graph.Nodes<JoinedNode>(node => node
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(row => row.PublicId));

            graph.Edges<JoinedEdge>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasEdgeKey(row => row.PublicId)
                .HasSourceReference(row => row.Source)
                .HasTargetReference(row => row.Target));
        });
    }

    private static void ConfigureJoinedEndpointTables(
        ModelBuilder model
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("JoinedScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<JoinedNode>()
            .ToTable("JoinedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<JoinedNode>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<JoinedEdge>()
            .ToTable("JoinedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<JoinedEdge>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<JoinedEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<JoinedEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<JoinedWindow>()
            .ToTable("JoinedWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<JoinedWindow>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<JoinedDuration>()
            .ToTable("JoinedDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<JoinedDuration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<JoinedDuration>()
            .Property(row => row.SectionKind)
            .HasConversion<byte>();
    }
}
