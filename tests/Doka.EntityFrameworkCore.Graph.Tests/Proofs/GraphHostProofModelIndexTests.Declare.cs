namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    private static void Declare<TGraph>(
        ModelBuilder model,
        string mode,
        bool hostNodes
    )
        where TGraph : GraphAccess
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<ProofScope>(instance => instance.HasGraphKey(row => row.PublicId));

            void Node(
                NodeBuilder<ProofNode> node
            )
            {
                node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.PublicId);

                if (mode is "host")
                {
                    node
                        .HasVersion(row => row.Version)
                        .HasIncarnation(row => row.Lifetime);
                }

                if (mode is "private")
                {
                    node.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("SelectedNodeProofs"));
                }
            }

            if (hostNodes)
            {
                graph.HostNodes<ProofNode>(Node);
            }
            else
            {
                graph.Nodes<ProofNode>(Node);
            }

            graph.Edges<ProofEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSourceReference(row => row.Source)
                .HasTargetReference(row => row.Target));

            if (mode is "private")
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("SelectedInstanceProofs"));
            }
        });
    }

    // WHY: EF can emit Enumerable calls as extension syntax which C# 14 rebinds to Span methods.
    // Exact known Host methods and Array.Clone preserve the selected semantics in real generated code.
    private static ValueComparer<byte[]> Bytes() => new(
        (left, right) => SelectedGraph.BytesEqual(left, right),
        value => SelectedGraph.BytesHash(value),
        value => (byte[])value.Clone());

    private static void ConfigureSplitInstances(
        ModelBuilder model,
        bool reverse,
        bool globalProof,
        string variant = "branches"
    )
    {
        ConfigureSplitTables(model, variant);

        var key = GraphKey.Components(
            (SplitScopeKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new SplitScopeKey(parts.Kind, parts.Id));

        model.HasGraph<SplitGraph>(graph =>
        {
            graph.IsDirected();

            void A() => graph.Instances<SplitScopeA>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)0,
                        row.Id,
                    })
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("SplitSourceAProofs")));

            void B() => graph.Instances<SplitScopeB>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)1,
                    row.Id,
                }));

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

            graph.Nodes<SplitNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            if (variant is "duplicate")
            {
                graph.Instances<SplitDuplicate>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)0,
                        row.Id,
                    }));
            }

            if (variant is "allmapped")
            {
                graph.Instances<SplitMapped>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Id,
                    }));
            }

            if (globalProof)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("SplitInstanceProofs"));
            }
        });
    }

    private static void ConfigureSplitTables(
        ModelBuilder model,
        string variant
    )
    {
        model
            .Entity<SplitScopeA>()
            .ToTable("SplitScopesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitScopeA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitScopeB>()
            .ToTable("SplitScopesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitScopeB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitNode>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (variant is "duplicate")
        {
            model
                .Entity<SplitDuplicate>()
                .ToTable("SplitDuplicate")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);
        }

        if (variant is "allmapped")
        {
            model
                .Entity<SplitMapped>()
                .ToTable("SplitMapped")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.Kind,
                    row.Id,
                });
        }
    }

    private static void ConfigureFamilyVariant(
        ModelBuilder model,
        string variant,
        bool reverse
    )
    {
        if (variant is "correlated" or "mixed")
        {
            ConfigureCorrelatedInstances(model, reverse, variant is "mixed");
        }
        else
        {
            ConfigureSplitInstances(model, reverse, true, variant);
        }
    }

    private static void ConfigureCorrelatedInstances(
        ModelBuilder model,
        bool reverse,
        bool mixed
    )
    {
        ConfigureCorrelatedTables(model);

        var key = GraphKey.Components(
            (CorrelatedKey value) => new
            {
                value.Kind,
                value.Flavor,
                value.Id,
            },
            parts => new CorrelatedKey(parts.Kind, parts.Flavor, parts.Id));

        model.HasGraph<CorrelatedGraph>(graph =>
        {
            graph.IsDirected();

            void A() => graph.Instances<CorrelatedA>(source =>
            {
                if (mixed)
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            row.Flavor,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)1,
                            row.Id,
                        });
                }
            });

            void B() => graph.Instances<CorrelatedB>(source =>
            {
                if (mixed)
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
            });

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

            graph.Nodes<CorrelatedNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Flavor,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("SplitInstanceProofs"));
        });
    }

    private static void ConfigureCorrelatedTables(
        ModelBuilder model
    )
    {
        model
            .Entity<CorrelatedA>()
            .ToTable("CorrelatedA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Flavor,
                row.Id,
            });

        model
            .Entity<CorrelatedB>()
            .ToTable("CorrelatedB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Kind,
                row.Id,
            });

        model
            .Entity<CorrelatedNode>()
            .ToTable("CorrelatedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);
    }
}
