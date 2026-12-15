namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool fixedInstance,
        bool nested,
        bool joined,
        string family,
        bool ambiguousNode = false
    )
    {
        ConfigureGuardNodes(model, family);

        Physical<GuardOriginalA>(model, "GuardOriginalA", joined, family);
        Physical<GuardOriginalB>(model, "GuardOriginalB", joined, family);

        ConfigureGuardRules(model, nested);
        ConfigureGuardOriginalJoins(model, joined, family);

        model
            .Entity<GuardOriginalA>()
            .HasQueryFilter(row => !row.Deleted);

        model
            .Entity<GuardOriginalB>()
            .HasQueryFilter(row => !row.Deleted);

        var scope = GraphKey.Components(
            (GuardScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new GuardScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (GuardNodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new GuardNodeKey(parts.Kind, parts.Name));

        var edge = GraphKey.Components(
            (GuardEdgeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new GuardEdgeKey(parts.Kind, parts.Name));

        if (fixedInstance)
        {
            model.HasGraph<GuardFixedGraph>(Definition);
        }
        else if (named)
        {
            model.HasGraph<GuardNamedGraph>(Definition);
        }
        else
        {
            model.HasGraph<GuardSimpleGraph>(Definition);
            model.HasGraph<GuardOtherGraph>(Definition);
        }

        // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
        // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            if (named)
            {
                graph.IsMultigraph();
            }

            if (fixedInstance)
            {
                graph.FixedInstance(11L);
            }
            else
            {
                graph.Instances<GuardScope>(source => source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)4,
                        row.Tenant,
                        row.Graph,
                    }));
            }

            graph.HostNodes<GuardNode>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                source.HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)7,
                        row.Name,
                    });

                if (fixedInstance)
                {
                    source.WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 1);
                }
                else if (nested)
                {
                    source.WhereSource(row => row.Enabled && row.Rules.Any(rule => rule.Enabled));
                }
                else
                {
                    source.WhereSource(row => row.Enabled);
                }
            });

            if (ambiguousNode)
            {
                graph.Nodes<GuardNode>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)7,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            if (family is not "same")
            {
                graph.HostNodes<GuardOtherNode>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)8,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<GuardOriginalA>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                if (joined)
                {
                    if (family is "same")
                    {
                        source.HasSourceReference<GuardNode>(row => row.FromNode!);
                    }
                    else
                    {
                        source.HasSourceReference<GuardOtherNode>(row => row.OtherFromNode!);
                    }

                    if (family is "disjoint")
                    {
                        source.HasTargetReference<GuardOtherNode>(row => row.OtherToNode!);
                    }
                    else
                    {
                        source.HasTargetReference<GuardNode>(row => row.ToNode!);
                    }
                }
                else
                {
                    if (family is "same")
                    {
                        source.HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.From,
                            });
                    }
                    else
                    {
                        source.HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)8,
                                Name = row.From,
                            });
                    }

                    if (family is "disjoint")
                    {
                        source.HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)8,
                                Name = row.To,
                            });
                    }
                    else
                    {
                        source.HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.To,
                            });
                    }
                }

                if (named)
                {
                    source.HasEdgeKey(
                        edge,
                        row => new
                        {
                            Kind = (byte)9,
                            row.Name,
                        });
                }

                source.WhereSource(row => row.Enabled);
            });

            graph.Edges<GuardOriginalB>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                if (joined)
                {
                    source
                        .HasSourceReference<GuardNode>(row => row.FromNode!)
                        .HasTargetReference<GuardNode>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.To,
                            });
                }

                if (named)
                {
                    source.HasEdgeKey(
                        edge,
                        row => new
                        {
                            Kind = (byte)9,
                            row.Name,
                        });
                }

                source.WhereSource(row => row.Enabled);
            });

            if (layout is not "none"
                && typeof(TGraph) != typeof(GuardOtherGraph))
            {
                graph.Adjacency(storage =>
                {
                    storage.ToTables("GuardAdj_");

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
    }

    private static void ConfigureGuardNodes(
        ModelBuilder model,
        string family
    )
    {
        model
            .Entity<GuardScope>()
            .ToTable("GuardScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model.Entity<GuardNode>();
        node
            .ToTable("GuardNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.StorageId,
            });

        node
            .Property(row => row.StorageId)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node
            .Property(row => row.Payload)
            .HasMaxLength(512);

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        node.HasQueryFilter(row => !row.Deleted);
        if (family is not "same")
        {
            var other = model
                .Entity<GuardOtherNode>()
                .ToTable("GuardOtherNodes")
                .UseStorageEngine("InnoDB");

            other.HasKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.StorageId,
            });

            other
                .Property(row => row.StorageId)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin")
                .ValueGeneratedNever();

            other
                .Property(row => row.Name)
                .HasMaxLength(80)
                .UseCollation("utf8mb4_unicode_ci");

            other.HasAlternateKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.Name,
            });
        }
        else
        {
            model.Ignore<GuardOtherNode>();
        }
    }

    private static void ConfigureGuardRules(
        ModelBuilder model,
        bool nested
    )
    {
        if (nested)
        {
            var rule = model
                .Entity<GuardRule>()
                .ToTable("GuardRules")
                .UseStorageEngine("InnoDB");

            rule.HasKey(row => row.Id);
            rule.Property<long>("GuardNodeGraph");
            rule.Property<long>("GuardNodeTenant");

            // WHY: The actual principal uses a converted char(36) GUID with binary UTF8 comparison.
            // Explicitly copy that FK representation rather than inheriting the table's unicode_ci default.
            rule
                .Property<Guid>("GuardNodeStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");

            rule
                .HasOne<GuardNode>()
                .WithMany(row => row.Rules)
                .HasForeignKey("GuardNodeGraph", "GuardNodeTenant", "GuardNodeStorageId");
        }
        else
        {
            model
                .Entity<GuardNode>()
                .Ignore(row => row.Rules);

            model.Ignore<GuardRule>();
        }
    }

    private static void ConfigureGuardOriginalJoins(
        ModelBuilder model,
        bool joined,
        string family
    )
    {
        if (joined)
        {
            if (family is "same")
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.FromNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.FromStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }
            else
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.OtherFromNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.FromStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }

            if (family is "disjoint")
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.OtherToNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.ToStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }
            else
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.ToNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.ToStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }

            model
                .Entity<GuardOriginalB>()
                .HasOne(row => row.FromNode)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.Graph,
                    row.Tenant,
                    row.FromStorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            model
                .Entity<GuardOriginalB>()
                .HasOne(row => row.ToNode)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.Graph,
                    row.Tenant,
                    row.ToStorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
