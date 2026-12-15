namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    internal static void Configure(
        ModelBuilder model,
        string mode = "host",
        bool adjacency = false
    )
    {
        var fixedGraph = mode is "fixed" or "fixed-literal" or "fixed-row-domain";
        ConfigureCoverageTables(model);
        DeclareCoverageGraph(model, mode, fixedGraph, adjacency);
    }

    private static void ConfigureCoverageTables(
        ModelBuilder model
    )
    {
        model
            .Entity<CoverageScope>()
            .ToTable("CoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("CoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .HasAlternateKey(row => new
            {
                row.ScopeId,
                row.Id,
            });

        model
            .Entity<CoverageRule>()
            .ToTable("CoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<CoverageRule>()
            .HasOne<CoverageNode>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => new
            {
                row.ScopeId,
                row.NodeId,
            })
            .HasPrincipalKey(row => new
            {
                row.ScopeId,
                row.Id,
            });
    }

    private static void DeclareCoverageGraph(
        ModelBuilder model,
        string mode,
        bool fixedGraph,
        bool adjacency
    )
    {
        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();

            if (fixedGraph)
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<CoverageScope>(instance => ConfigureCoverageInstance(instance, mode));
            }

            graph.HostNodes<CoverageNode>(node =>
            {
                node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Rules.Any(rule => rule.Enabled));

                if (!fixedGraph)
                {
                    node.HasGraphKey(row => row.ScopeId);
                }
            });

            DeclareGlobalProofs(graph, mode, fixedGraph);

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("CoverageAdj"));
            }

            if (mode is not "disabled")
            {
                DeclareProof(graph, mode);
            }
        });
    }

    private static void ConfigureCoverageInstance(
        InstanceBuilder<CoverageScope> instance,
        string mode
    )
    {
        instance.HasGraphKey(row => row.Id);

        if (mode is not ("private"
            or "global"
            or "disabled"
            or "missing-version"
            or "mixed-global-reverse"
            or "private-split"
            or "duplicate-private"))
        {
            instance.HasVersion(row => row.Revision);
        }

        if (mode is not ("mixed"
            or "private"
            or "global"
            or "disabled"
            or "missing-incarnation"
            or "mixed-global"
            or "private-split"
            or "duplicate-private"))
        {
            instance.HasIncarnation(row => row.Incarnation);
        }

        if (mode is "mixed")
        {
            instance.PrivateProofs(proof => proof
                .Incarnation()
                .ToTable("CoverageInstanceTokens"));
        }

        if (mode is "private" or "duplicate-private")
        {
            instance.PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("CoverageInstanceTokens"));
        }

        if (mode is "private-split")
        {
            instance.PrivateProofs(proof => proof
                .Version()
                .ToTable("CoverageInstanceTokens"));
        }
    }

    private static void DeclareGlobalProofs(
        GraphModelBuilder<CoverageGraph> graph,
        string mode,
        bool fixedGraph
    )
    {
        if (mode is "global" || fixedGraph)
        {
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("CoverageGlobalTokens"));
        }

        if (mode is "mixed-global" or "private-split" or "duplicate-private")
        {
            graph.PrivateInstanceProofs(proof => proof
                .Incarnation()
                .ToTable("CoverageGlobalTokens"));
        }

        if (mode is "mixed-global-reverse")
        {
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("CoverageGlobalTokens"));
        }
    }

    private static void DeclareProof(
        GraphModelBuilder<CoverageGraph> graph,
        string mode
    )
    {
        if (mode is "wrong-domain")
        {
            graph.HasHostReadProof<Guid>(
                "rule-admission",
                proof => proof
                    .FromInstance<CoverageScope>()
                    .HostNodes<CoverageNode>());

            return;
        }

        graph.HasHostReadProof<long>(
            "rule-admission",
            proof =>
            {
                if (mode is "global" or "fixed" or "fixed-literal" or "fixed-row-domain")
                {
                    proof.FromPrivateInstance();
                }
                else if (mode is not "no-owner")
                {
                    proof.FromInstance<CoverageScope>();
                }

                if (mode is "wrong-kind")
                {
                    proof.Nodes<CoverageNode>();
                }
                else
                {
                    proof.HostNodes<CoverageNode>();
                }

                if (mode is "fixed" or "missing-domain")
                {
                    proof.FixedDependency<CoverageRule>();
                }
                else if (mode is "fixed-literal")
                {
                    var shape = GraphKey.Components((long key) => new { Value = key }, parts => parts.Value);

                    proof.DependencyComponents(shape, (CoverageRule row) => new { Value = 7L });
                }
                else
                {
                    proof.Dependency<CoverageRule>(
                        rule => rule.ScopeId,
                        mode is "wrong-root"
                            ? "MissingRoot"
                            : null);
                }
            });
    }

    internal static void ConfigureFixedValue(
        ModelBuilder model
    )
    {
        model
            .Entity<CoverageNode>()
            .ToTable("FixedValueCoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<CoverageRule>()
            .ToTable("FixedValueCoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<FixedValueCoverageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(new FamilyId(Guid.Parse("33333333-3333-3333-3333-333333333333")));

            graph.HostNodes<CoverageNode>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("FixedValueCoverageProofs"));

            graph.HasHostReadProof<FamilyId>(
                "fixed-value-domain",
                proof => proof
                    .FromPrivateInstance()
                    .HostNodes<CoverageNode>()
                    .FixedDependency<CoverageRule>());
        });
    }

    internal static void ConfigureStructuralFixed(
        ModelBuilder model,
        bool coverage
    )
    {
        model
            .Entity<CoverageNode>()
            .ToTable("StructuralFixedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<CoverageRule>()
            .ToTable("StructuralFixedRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<StructuralFixedGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(StructuralFixedKey);

            graph.HostNodes<CoverageNode>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("StructuralFixedProofs"));

            if (coverage)
            {
                graph.HasHostReadProof<byte[]>(
                    "structural-fixed",
                    proof => proof
                        .FromPrivateInstance()
                        .HostNodes<CoverageNode>()
                        .FixedDependency<CoverageRule>());
            }
        });
    }
}
