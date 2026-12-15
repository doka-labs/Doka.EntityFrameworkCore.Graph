namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        string mode = "direct",
        string tablePrefix = "StoreAdj_"
    )
    {
        ConfigureStoreEntities(model, mode);
        var scope = GraphKey.Components(
            (ScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new ScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        var original = GraphKey.Components(
            (OriginalKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new OriginalKey(parts.Kind, parts.Name));

        if (named)
        {
            model.HasGraph<NamedStoreGraph>(Definition);
        }
        else
        {
            model.HasGraph<SimpleStoreGraph>(Definition);
        }

        // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
        // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            if (mode is "text-kind" or "number-kind")
            {
                graph
                    .IsMixed()
                    .AllowSelfEdges();
            }
            else
            {
                graph
                    .IsUndirected()
                    .AllowSelfEdges();
            }

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<InstanceRow>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    Domain = (byte)2,
                    row.Tenant,
                    row.Graph,
                }));

            graph.HostNodes<NodeRow>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled));

            if (mode is "families")
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)4,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }
            else if (mode is "aliases")
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<OriginalA>(source =>
            {
                source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    });

                if (mode is "joined")
                {
                    source
                        .HasSourceReference<NodeRow>(row => row.FromNode!)
                        .HasTargetReference<NodeRow>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.To,
                            });
                }

                if (mode is "text-kind")
                {
                    source.HasKind(row => row.KindText, "D", "U");
                }
                else if (mode is "number-kind")
                {
                    source.HasKind(row => row.KindNumber, 10, 20);
                }

                source.WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        original,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Edges<OriginalB>(source =>
            {
                source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    });

                if (mode is "joined")
                {
                    source
                        .HasSourceReference<NodeRow>(row => row.FromNode!)
                        .HasTargetReference<NodeRow>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.To,
                            });
                }

                if (mode is "text-kind")
                {
                    source.HasKind(row => row.KindText, "D", "U");
                }
                else if (mode is "number-kind")
                {
                    source.HasKind(row => row.KindNumber, 10, 20);
                }

                source.WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        original,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Adjacency(storage =>
            {
                storage.ToTables(tablePrefix);

                if (layout is "nodes" or "both")
                {
                    storage.CompactNodeReferences();
                }

                if (layout is "originals" or "both")
                {
                    storage.CompactOriginalReferences();
                }
            });
        }
    }

    private static void ConfigureFixed(
        ModelBuilder model
    )
    {
        Configure(model, "both", named: false);
        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        model.HasGraph<FixedStoreGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges()
                .FixedInstance(7L);

            graph.HostNodes<NodeRow>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalB>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Adjacency(storage => storage
                .ToTables("StoreFixed_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void ConfigureStoreEntities(
        ModelBuilder model,
        string mode
    )
    {
        model
            .Entity<InstanceRow>()
            .ToTable("StoreInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model
            .Entity<NodeRow>()
            .ToTable("StoreNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Physical,
        });

        node
            .Property(row => row.Physical)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        OriginalMapping<OriginalA>(model, "StoreOriginalA", mode is "joined");
        OriginalMapping<OriginalB>(model, "StoreOriginalB", mode is "joined");
    }
}
