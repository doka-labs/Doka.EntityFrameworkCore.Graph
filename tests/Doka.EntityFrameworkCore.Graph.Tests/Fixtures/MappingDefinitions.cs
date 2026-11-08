namespace Doka.EntityFrameworkCore.Graph.Tests;

public static class MappingDefinitions
{
    public static void ConfigureMalformedSimpleOwner(
        ModelBuilder model
    ) => ConfigureMalformedSimpleOwner(model, GraphKind.Directed);

    public static void ConfigureMalformedSimpleOwner(
        ModelBuilder model,
        GraphKind kind
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("AliasScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<OwnerAliasNode>()
            .ToTable("AliasNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasNode>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasEdge>()
            .ToTable("AliasEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasEdge>()
            .Property(row => row.FromKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasEdge>()
            .Property(row => row.ToKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .ToTable("AliasWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.FromKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.ToKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.WrongRoot)
            .HasConversion<byte>();

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var node = GraphKey.Components(
            (OwnerAliasNodeKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new OwnerAliasNodeKey(parts.Kind, parts.LocalId));

        var edge = GraphKey.Components(
            (SimpleEdgeKey<OwnerAliasNodeKey> key) => new
            {
                A = key.First.Kind,
                B = key.First.LocalId,
                C = key.Second.Kind,
                D = key.Second.LocalId,
                E = key.First.ExtraKind,
            },
            parts => new SimpleEdgeKey<OwnerAliasNodeKey>(
                new OwnerAliasNodeKey(parts.A, parts.B),
                new OwnerAliasNodeKey(parts.C, parts.D),
                parts.E));

        model.HasGraph<OwnerMalformedGraph>(graph =>
        {
            if (kind == GraphKind.Undirected)
            {
                graph.IsUndirected();
            }
            else
            {
                graph.IsDirected();
            }

            graph.Instances<SourceScope>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    }));

            graph.Nodes<OwnerAliasNode>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasNodeKey(
                    node,
                    value => new
                    {
                        value.Kind,
                        value.LocalId,
                    }));

            graph.Edges<OwnerAliasEdge>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasSource(
                    node,
                    value => new
                    {
                        Kind = value.FromKind,
                        LocalId = value.FromLocalId,
                    })
                .HasTarget(
                    node,
                    value => new
                    {
                        Kind = value.ToKind,
                        LocalId = value.ToLocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<OwnerAliasWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            value => new
                            {
                                value.TenantId,
                                value.SourceId,
                            })
                        .HasEdgeKey(
                            edge,
                            value => new
                            {
                                A = value.FromKind,
                                B = value.FromLocalId,
                                C = value.ToKind,
                                D = value.ToLocalId,
                                E = value.WrongRoot,
                            })
                        .HasWindow(value => value.FromUtc, value => value.UntilUtc))));
        });
    }

    public static void ConfigureSimpleOwners(
        ModelBuilder model,
        GraphKind kind,
        bool shared = false,
        bool filtered = false,
        bool graphOwned = true,
        bool hostFiltered = false
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("OwnerScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<OwnerNode>()
            .ToTable("OwnerNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerWindow>()
            .ToTable("OwnerWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerWindow>()
            .Property(row => row.Direction)
            .HasConversion<byte>()
            .HasColumnName("edge_direction");

        model
            .Entity<OwnerWindow>()
            .Property(row => row.Participates)
            .HasDefaultValue(true);

        if (hostFiltered)
        {
            model
                .Entity<OwnerWindow>()
                .HasQueryFilter(row => row.Participates);
        }

        if (kind == GraphKind.Mixed)
        {
            model
                .Entity<OwnerMixedEdge>()
                .ToTable("OwnerMixedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<OwnerMixedEdge>()
                .Property(row => row.Direction)
                .HasConversion<byte>();

            DeclareOwnerGraph<OwnerMixedGraph>(model, kind, filtered, graphOwned);
        }
        else
        {
            model
                .Entity<OwnerFixedEdge>()
                .ToTable("OwnerFixedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            if (kind == GraphKind.Directed)
            {
                DeclareOwnerGraph<OwnerDirectedGraph>(model, kind, filtered, graphOwned);
            }
            else
            {
                DeclareOwnerGraph<OwnerUndirectedGraph>(model, kind, filtered, graphOwned);
            }

            if (shared)
            {
                if (kind == GraphKind.Directed)
                {
                    DeclareOwnerGraph<OwnerUndirectedGraph>(model, GraphKind.Undirected, false, graphOwned);
                }
                else
                {
                    DeclareOwnerGraph<OwnerDirectedGraph>(model, GraphKind.Directed, false, graphOwned);
                }
            }
        }
    }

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

            graph.Instances<SourceScope>(row => row
                .HasGraphKey(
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

    public static void ConfigureJoinedEndpoints(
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
            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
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
                    duration => duration
                        .Segments<JoinedDuration>(section =>
                            section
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

            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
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

            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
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

    public static void ConfigureFamily(
        ModelBuilder model
    )
    {
        model
            .Entity<FamilyTree>()
            .ToTable("FamilyTrees")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyUser>()
            .ToTable("FamilyUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyUser>()
            .Property(row => row.DisplayName)
            .HasMaxLength(200);

        model
            .Entity<FamilyMember>()
            .ToTable("FamilyMembers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FamilyTreeId,
                row.UserId,
            });

        model
            .Entity<FamilyMember>()
            .HasOne(row => row.User)
            .WithMany()
            .HasForeignKey(row => row.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<FamilyRelation>()
            .ToTable("FamilyRelations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FamilyTreeId,
                row.ParentUserId,
                row.ChildUserId,
            });

        model.HasGraph<FamilyGraph>(graph =>
        {
            graph
                .HasIdentity("family")
                .IsDirected();

            graph.Instances<FamilyTree>(instance => instance
                .GraphOwned()
                .HasGraphKey(row => row.Id));

            graph.Nodes<FamilyMember>(node => node
                .HasGraphKey(row => row.FamilyTreeId)
                .HasNodeKey(row => row.UserId)
                .HasEntity(row => row.User));

            graph.Edges<FamilyRelation>(edge => edge
                .HasGraphKey(row => row.FamilyTreeId)
                .HasSource(row => row.ParentUserId)
                .HasTarget(row => row.ChildUserId));
        });
    }

    public static void ConfigureScim(
        ModelBuilder model
    ) => ConfigureScim(model, false);

    public static void ConfigureOptionalScim(
        ModelBuilder model
    ) => ConfigureScim(model, true);

    private static void ConfigureScim(
        ModelBuilder model,
        bool optionalProjections
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("SourceScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<ResourceRow>()
            .ToTable("Resources")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });

        model
            .Entity<ScimUser>()
            .ToTable("ScimUsers", table => table.HasCheckConstraint("CK_ScimUserKind", "Kind = 0"))
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });

        model
            .Entity<ScimUser>()
            .Property(row => row.Kind)
            .HasDefaultValue((byte)0);

        model
            .Entity<ScimUser>()
            .Property(row => row.UserName)
            .HasMaxLength(200);

        model
            .Entity<ScimUser>()
            .HasOne<ResourceRow>()
            .WithOne(row => row.User)
            .HasForeignKey<ScimUser>(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<ScimGroup>()
            .ToTable("ScimGroups", table => table.HasCheckConstraint("CK_ScimGroupKind", "Kind = 1"))
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });

        model
            .Entity<ScimGroup>()
            .Property(row => row.Kind)
            .HasDefaultValue((byte)1);

        model
            .Entity<ScimGroup>()
            .Property(row => row.DisplayName)
            .HasMaxLength(200);

        model
            .Entity<ScimGroup>()
            .HasOne<ResourceRow>()
            .WithOne(row => row.Group)
            .HasForeignKey<ScimGroup>(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<MembershipRow>()
            .ToTable("Memberships")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Id,
            });

        model
            .Entity<MembershipRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<MembershipRow>()
            .Property(row => row.Origin)
            .HasMaxLength(100)
            .HasDefaultValue("scim");

        model
            .Entity<MembershipRow>()
            .Property(row => row.Note)
            .HasMaxLength(500);

        model
            .Entity<MembershipRow>()
            .Property(row => row.Cost)
            .HasPrecision(28, 8);

        model
            .Entity<MembershipRow>()
            .HasOne(row => row.Member)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.MemberKind,
                row.MemberLocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<MembershipRow>()
            .HasOne(row => row.Group)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.GroupKind,
                row.GroupLocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<SourceScope>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        model
            .Entity<ResourceRow>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        model
            .Entity<MembershipRow>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var node = GraphKey.Components(
            (ResourceKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<ScimGraph>(graph =>
        {
            graph
                .HasIdentity("scim-memberships")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .WhereSource(row => row.IsActive)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<ResourceRow>(nodes =>
            {
                nodes
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.TenantId,
                            row.SourceId,
                        })
                    .HasNodeKey(
                        node,
                        row => new
                        {
                            row.Kind,
                            row.LocalId,
                        })
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation)
                    .DefaultOrder(order => order.Descending(row => row.Kind));

                if (optionalProjections)
                {
                    nodes
                        .HasOptionalEntity(row => row.User, row => row.Kind == 0)
                        .HasOptionalEntity(row => row.Group, row => row.Kind == 1);
                }
                else
                {
                    nodes
                        .HasEntity(row => row.User!, row => row.Kind == 0)
                        .HasEntity(row => row.Group!, row => row.Kind == 1);
                }
            });

            graph.Edges<MembershipRow>(edges => edges
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.Member)
                .HasTargetReference(row => row.Group)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation)
                .HasData(
                    ScimGraph.Relations,
                    data => data
                        .Map(value => value.Origin, row => row.Origin)
                        .Map(value => value.Note, row => row.Note))
                .HasData(
                    ScimGraph.OptionalRelations,
                    data => data
                        .MapOptional(value => value.Origin, row => row.Origin)
                        .MapOptional(value => value.Note, row => row.Note))
                .HasData(ScimGraph.Note, data => data.Value(row => row.Note))
                .Costs(
                    ScimGraph.Assignment,
                    costs => costs
                        .Read(row => row.Cost ?? 0m)
                        .WriteTo(row => row.Cost))
                .Costs(
                    ScimGraph.Adjustment,
                    costs => costs
                        .Read(row => row.Adjustment)
                        .WriteTo(row => row.Adjustment)));
        });
    }

    public static void ConfigureRoutes(
        ModelBuilder model
    )
    {
        model
            .Entity<RouteScope>()
            .ToTable("RouteScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RouteNode>()
            .ToTable("RouteNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RouteEdge>()
            .ToTable("RouteEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RouteEdge>()
            .Property(row => row.Balance)
            .HasPrecision(28, 8);

        model
            .Entity<RouteEdge>()
            .Property(row => row.CalendarZone)
            .HasMaxLength(100);

        model
            .Entity<RouteEdge>()
            .Property(row => row.CalendarDay)
            .HasConversion<byte>();

        model
            .Entity<RouteEdge>()
            .Property(row => row.AvailabilityRule)
            .HasConversion<byte>();

        model
            .Entity<EdgeWindow>()
            .ToTable("EdgeWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<EdgeWindow>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<DurationRow>()
            .ToTable("DurationSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<DurationRow>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<PeriodicRow>()
            .ToTable("PeriodicRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RuleExclusion>()
            .ToTable("RuleExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<CalendarExclusion>()
            .ToTable("CalendarExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model.HasGraph<RouteGraph>(graph =>
        {
            graph
                .HasIdentity("routes")
                .IsDirected()
                .IsMultigraph();

            graph.Time(time => time
                .UseInputConverter(new UtcDateTimeConverter())
                .RejectPrecisionLoss());

            graph.Instances<RouteScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<RouteNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row)
                .Validity(time => time
                    .SingleInterval(row => row.OpenFromUtc, row => row.OpenUntilUtc)
                    .HasPresence(row => row.HasAvailability))
                .TransferRules(row => row.MinimumTransfer, row => row.MaximumWait));

            graph.Edges<RouteEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .Costs(
                        RouteGraph.Fare,
                        costs => costs
                            .Read(row => row.Fare)
                            .WriteTo(row => row.Fare))
                    .Costs(
                        RouteGraph.Balance,
                        costs => costs
                            .Read(row => row.Balance)
                            .WriteTo(row => row.Balance))
                    .Costs(RouteGraph.Hop, costs => costs.Constant(1L))
                    .Durations(
                        RouteGraph.Travel,
                        duration => duration
                            .Read(row => row.FixedDuration)
                            .WriteTo(row => row.FixedDuration))
                    .Durations(RouteGraph.Constant, duration => duration.Constant(TimeSpan.Zero))
                    .Durations(
                        RouteGraph.Profile,
                        duration => duration
                            .RequireFifo()
                            .Segments<DurationRow>(row => row
                                .GraphOwnedRows()
                                .HasGraphKey(value => value.GraphId)
                                .HasEdgeKey(value => value.EdgeId)
                                .HasWindow(value => value.FromUtc, value => value.UntilUtc)
                                .HasKind(value => value.Kind)
                                .HasBaseDuration(value => value.BaseDuration)
                                .HasLinearOrigin(value => value.OriginUtc)
                                .HasLinearRate(value => value.ChangeTicks, value => value.ElapsedTicks)))
                    .JourneyAvailabilityRule(row => row.AvailabilityRule)
                    .HasData(
                        RouteGraph.Schedule,
                        data => data
                            .Map(value => value.TimeZoneId, row => row.CalendarZone)
                            .Map(value => value.Day, row => row.CalendarDay)
                            .Map(value => value.Start, row => row.LocalOpen)
                            .Map(value => value.End, row => row.LocalClose)
                            .SetConstant(row => row.CalendarEnabled, true));

                edge.Validity(time => time
                    .MultipleIntervals()
                    .Intervals<EdgeWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                    .Recurring<PeriodicRow>(rule => rule
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasRuleKey(row => row.Id)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FirstFromUtc, row.FirstUntilUtc),
                            row.Period,
                            new GraphRecurrenceBounds(row.Count, row.UntilUtc, null)))
                        .Exceptions<RuleExclusion>(window => window
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc)))
                    .Recurring<RouteEdge>(rule => rule
                        .WhereSource(row => row.CalendarEnabled)
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Id)
                        .HasRuleKey(row => row.Id)
                        .OnClearSet(row => row.CalendarEnabled, false)
                        .Read(row => new GraphRecurrence.Calendar(
                            new GraphCalendarPattern.Weekly(1, row.CalendarDay),
                            row.CalendarZone,
                            row.CalendarAnchorUtc,
                            new GraphCalendarWindow.LocalBoundaries(row.LocalOpen, row.LocalClose, 0, null),
                            new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Earlier),
                            GraphGeneratedWindowPolicy.SkipOccurrence,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<CalendarExclusion>(window => window
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasRuleKey(row => row.EdgeId)
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc))));
            });
        });
    }

    public static void ConfigureShadow(
        ModelBuilder model
    )
    {
        model
            .Entity<ShadowNode>()
            .ToTable("ShadowNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ShadowNode>()
            .Property<Guid>("GraphId");

        model
            .Entity<ShadowNode>()
            .Property<long>("_nodeCode")
            .HasColumnName("NodeCode")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        model
            .Entity<ShadowNode>()
            .Ignore(row => row.DebugCode);

        model.HasGraph<ShadowGraph>(graph =>
        {
            graph.IsUndirected();
            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<ShadowNode>(node => node
                .HasGraphKey<Guid>("GraphId")
                .HasNodeKey<long>("_nodeCode"));

            graph.Edges<BasicEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    public static void ConfigureFixed(
        ModelBuilder model
    )
    {
        model
            .Entity<FixedNode>()
            .ToTable("FixedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FixedNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FixedEdge>()
            .ToTable("FixedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FromId,
                row.ToId,
            });

        model.HasGraph<FixedGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(new FamilyId(Guid.Empty));

            graph.Nodes<FixedNode>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Incarnation()
                    .ToTable("FixedNodeProofs")));

            graph.Edges<FixedEdge>(edge => edge
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("FixedInstanceProofs"));
        });
    }

    public static void ConfigureComponentOwners(
        ModelBuilder model
    )
    {
        ConfigureScim(model);
        model
            .Entity<ComponentWindow>()
            .ToTable("ComponentWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentRule>()
            .ToTable("ComponentRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentExclusion>()
            .ToTable("ComponentExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentDuration>()
            .ToTable("ComponentDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentDuration>()
            .Property(row => row.SectionKind)
            .HasConversion<byte>();

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var key = GraphKey.Components(
            (ResourceKey value) => new
            {
                value.Kind,
                value.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<ComponentOwnerGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    }));

            graph.Nodes<ResourceRow>(node => node
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.LocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ComponentWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasNodeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                    .Recurring<ComponentRule>(rule => rule
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasNodeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasRuleKey(
                            key,
                            row => new
                            {
                                Kind = row.RuleKind,
                                LocalId = row.RuleLocalId,
                            })
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null))))));

            graph.Edges<MembershipRow>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasEdgeKey(
                    key,
                    row => new
                    {
                        Kind = row.MemberKind,
                        LocalId = row.MemberLocalId,
                    })
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = row.MemberKind,
                        LocalId = row.MemberLocalId,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = row.GroupKind,
                        LocalId = row.GroupLocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ComponentWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                    .Recurring<ComponentRule>(rule => rule
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasRuleKey(
                            key,
                            row => new
                            {
                                Kind = row.RuleKind,
                                LocalId = row.RuleLocalId,
                            })
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<ComponentExclusion>(exception => exception
                            .GraphOwnedRows()
                            .HasGraphKey(
                                scope,
                                row => new
                                {
                                    row.TenantId,
                                    row.SourceId,
                                })
                            .HasRuleKey(
                                key,
                                row => new
                                {
                                    row.Kind,
                                    row.LocalId,
                                })
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc))))
                .Durations(
                    new GraphDurations("component-profile"),
                    duration => duration
                        .Segments<ComponentDuration>(section => section
                            .GraphOwnedRows()
                            .HasGraphKey(
                                scope,
                                row => new
                                {
                                    row.TenantId,
                                    row.SourceId,
                                })
                            .HasEdgeKey(
                                key,
                                row => new
                                {
                                    row.Kind,
                                    row.LocalId,
                                })
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                            .HasKind(row => row.SectionKind)
                            .HasBaseDuration(row => row.BaseDuration)
                            .HasLinearOrigin(row => row.OriginUtc)
                            .HasLinearRate(row => row.ChangeTicks, row => row.ElapsedTicks))));
        });
    }
}
