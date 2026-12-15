namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    internal static void ConfigureSourceBindings(
        ModelBuilder model,
        bool fixedGraph = false,
        bool aliases = false,
        bool sourcePredicate = true
    )
    {
        ConfigureBoundSourceTables(model, fixedGraph);

        if (aliases)
        {
            ConfigureBoundSourceAliases(model);
        }

        DeclareBoundSourceGraph(model, fixedGraph, sourcePredicate);
    }

    private static void ConfigureBoundSourceTables(
        ModelBuilder model,
        bool fixedGraph
    )
    {
        model
            .Entity<BoundSourceNode>()
            .ToTable("BoundSourceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Payload)
            .HasMaxLength(256);

        if (!fixedGraph)
        {
            model
                .Entity<CoverageScope>()
                .ToTable("BoundSourceScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageScope>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<BoundSourceNode>()
                .HasOne<CoverageScope>()
                .WithMany()
                .HasForeignKey(row => row.ScopeId);
        }
    }

    private static void ConfigureBoundSourceAliases(
        ModelBuilder model
    )
    {
        model
            .Entity<BoundSourceNodeAlias>()
            .ToTable("BoundSourceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BoundSourceNodeAlias>()
            .Property(row => row.Payload)
            .HasMaxLength(256);

        model
            .Entity<BoundSourceNode>()
            .HasOne<BoundSourceNodeAlias>()
            .WithOne()
            .HasForeignKey<BoundSourceNodeAlias>(row => row.StorageId);

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.ScopeId)
            .HasColumnName("ScopeId");

        model
            .Entity<BoundSourceNodeAlias>()
            .Property(row => row.ScopeId)
            .HasColumnName("ScopeId");

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<BoundSourceNodeAlias>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Payload)
            .HasColumnName("Payload");

        model
            .Entity<BoundSourceNodeAlias>()
            .Property(row => row.Payload)
            .HasColumnName("Payload");

        model
            .Entity<BoundScopeAlias>()
            .ToTable("BoundSourceScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .HasOne<BoundScopeAlias>()
            .WithOne()
            .HasForeignKey<BoundScopeAlias>(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Revision)
            .HasColumnName("Revision");

        model
            .Entity<BoundScopeAlias>()
            .Property(row => row.Revision)
            .HasColumnName("Revision");

        model
            .Entity<CoverageScope>()
            .Property(row => row.Incarnation)
            .HasColumnName("Incarnation");

        model
            .Entity<BoundScopeAlias>()
            .Property(row => row.Incarnation)
            .HasColumnName("Incarnation");
    }

    private static void DeclareBoundSourceGraph(
        ModelBuilder model,
        bool fixedGraph,
        bool sourcePredicate
    )
    {
        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();

            if (fixedGraph)
            {
                graph
                    .FixedInstance(7L)
                    .PrivateInstanceProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("BoundSourceFixedProofs"));
            }
            else
            {
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));
            }

            graph.HostNodes<BoundSourceNode>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (sourcePredicate)
                {
                    node.WhereSource(row => row.Enabled);
                }

                if (!fixedGraph)
                {
                    node.HasGraphKey(row => row.ScopeId);
                }
            });

            graph.HasHostReadProof<long>(
                "source-routes",
                proof =>
                {
                    if (fixedGraph)
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<CoverageScope>();
                    }

                    proof.HostNodes<BoundSourceNode>();
                });
        });
    }

    internal static void ConfigureIndependentOwners(
        ModelBuilder model,
        bool aliases
    )
    {
        ConfigureIndependentOwnerTables(model);

        if (aliases)
        {
            ConfigureIndependentOwnerAliases(model);
        }

        model.HasGraph<FirstOwnerGraph>(graph => DeclareIndependentOwnerGraph(graph, row => row.V1, row => row.I1));
        model.HasGraph<SecondOwnerGraph>(graph => DeclareIndependentOwnerGraph(graph, row => row.V2, row => row.I2));
    }

    private static void ConfigureIndependentOwnerTables(
        ModelBuilder model
    )
    {
        model
            .Entity<IndependentOwner>()
            .ToTable("IndependentOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .ToTable("IndependentNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Payload)
            .HasMaxLength(256);
    }

    private static void ConfigureIndependentOwnerAliases(
        ModelBuilder model
    )
    {
        model
            .Entity<IndependentOwnerAlias>()
            .ToTable("IndependentOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentOwner>()
            .HasOne<IndependentOwnerAlias>()
            .WithOne()
            .HasForeignKey<IndependentOwnerAlias>(row => row.Id);

        model
            .Entity<IndependentOwner>()
            .Property(row => row.V1)
            .HasColumnName("V1");

        model
            .Entity<IndependentOwnerAlias>()
            .Property(row => row.FirstRevision)
            .HasColumnName("V1");

        model
            .Entity<IndependentOwner>()
            .Property(row => row.V2)
            .HasColumnName("V2");

        model
            .Entity<IndependentOwnerAlias>()
            .Property(row => row.SecondRevision)
            .HasColumnName("V2");

        model
            .Entity<IndependentOwner>()
            .Property(row => row.I1)
            .HasColumnName("I1");

        model
            .Entity<IndependentOwnerAlias>()
            .Property(row => row.FirstIncarnation)
            .HasColumnName("I1");

        model
            .Entity<IndependentOwner>()
            .Property(row => row.I2)
            .HasColumnName("I2");

        model
            .Entity<IndependentOwnerAlias>()
            .Property(row => row.SecondIncarnation)
            .HasColumnName("I2");
    }

    private static void DeclareIndependentOwnerGraph<TGraph>(
        GraphModelBuilder<TGraph> graph,
        Expression<Func<IndependentOwner, long>> version,
        Expression<Func<IndependentOwner, Guid>> incarnation
    )
        where TGraph : GraphAccess
    {
        graph.IsDirected();
        graph.Instances<IndependentOwner>(instance => instance
            .HasGraphKey(row => row.Id)
            .HasVersion(version)
            .HasIncarnation(incarnation));

        graph.HostNodes<BoundSourceNode>(node => node
            .HasGraphKey(row => row.ScopeId)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.HasHostReadProof<long>(
            "independent",
            proof => proof
                .FromInstance<IndependentOwner>()
                .HostNodes<BoundSourceNode>());
    }
}
