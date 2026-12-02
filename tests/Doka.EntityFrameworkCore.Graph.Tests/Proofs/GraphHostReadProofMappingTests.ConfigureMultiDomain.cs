namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    internal static void ConfigureMultiDomain(
        ModelBuilder model,
        bool reverse = false
    )
    {
        model
            .Entity<CoverageScope>()
            .ToTable("MultiDomainScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("MultiDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<MultiDomainRule>()
            .ToTable("MultiDomainRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<MultiDomainRule>()
            .HasOne<CoverageScope>()
            .WithMany()
            .HasForeignKey(row => row.SourceScopeId);

        model
            .Entity<MultiDomainRule>()
            .HasOne<CoverageScope>()
            .WithMany()
            .HasForeignKey(row => row.TargetScopeId);

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CoverageScope>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CoverageNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>("both-domains", proof => ConfigureProof(proof, reverse));
        });

        // WHY: Reversing an equivalent named declaration must preserve the same finite set,
        // while repeated bindings inside each callback remain idempotent.
        model.HasGraph<CoverageGraph>(graph => graph.HasHostReadProof<long>(
            "both-domains",
            proof => ConfigureProof(proof, !reverse)));

        static void ConfigureProof(
            GraphHostReadProofBuilder<long> proof,
            bool reversed
        )
        {
            proof
                .FromInstance<CoverageScope>()
                .HostNodes<CoverageNode>();

            if (reversed)
            {
                proof
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId)
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId)
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId);
            }
            else
            {
                proof
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId)
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId)
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId);
            }
        }
    }

    private static void ConfigureLegacyProjection(
        ModelBuilder model,
        int version,
        bool extraHostIndex
    )
    {
        model
            .Entity<BasicScope>()
            .ToTable("LegacyProjectionScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ProjectionParticipation>()
            .ToTable("LegacyProjectionRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProjectionTarget>()
            .ToTable("LegacyProjectionTargets")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        // WHY: This is an absent-feature byte control; real provider identities now select creation profile v5.
        model
            .Entity<BasicScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProjectionParticipation>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ProjectionTarget>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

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

        if (extraHostIndex)
        {
            model
                .Entity<ProjectionTarget>()
                .HasIndex(
                    row => new
                    {
                        row.PartitionId,
                        row.StorageId,
                    },
                    "HostProjectionLookup");
        }

        if (version == 3)
        {
            model
                .Entity<BasicScope>()
                .Property(row => row.Id)
                .Metadata
                .SetValueComparer(
                    new ValueComparer<Guid>(
                        (left, right) => left == right,
                        value => value.GetHashCode(),
                        value => value));
        }

        model.HasGraph<ProjectionGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<ProjectionParticipation>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row.Entity));

            if (version == 2)
            {
                graph.Adjacency(storage => storage.ToTables("LegacyProjectionAdj"));
            }
        });
    }

    internal static void ConfigureComposite(
        ModelBuilder model,
        bool reverse
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("CompositeCoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<CompositeRule>()
            .ToTable("CompositeCoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        var normal = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        model.HasGraph<CompositeCoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
                    normal,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeRule>(node => node
                .HasGraphKey(
                    normal,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<ScopeKey>(
                "composite-domains",
                proof =>
                {
                    proof
                        .FromInstance<SourceScope>()
                        .HostNodes<CompositeRule>();

                    if (reverse)
                    {
                        var shape = GraphKey.Components(
                            (ScopeKey key) => new
                            {
                                key.SourceId,
                                key.TenantId,
                            },
                            parts => new ScopeKey(parts.TenantId, parts.SourceId));

                        proof.DependencyComponents(
                            shape,
                            (CompositeRule row) => new
                            {
                                row.SourceId,
                                row.TenantId,
                            });
                    }
                    else
                    {
                        proof.DependencyComponents(
                            normal,
                            (CompositeRule row) => new
                            {
                                row.TenantId,
                                row.SourceId,
                            });
                    }
                });
        });
    }

    internal static void ConfigureShared(
        ModelBuilder model,
        bool named
    )
    {
        model
            .Entity<CoverageScope>()
            .ToTable("SharedCoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("SharedCoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesA")
            .ToTable("CoverageRulesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesB")
            .ToTable("CoverageRulesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesA")
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesB")
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CoverageScope>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CoverageNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "named-dependency",
                proof => proof
                    .FromInstance<CoverageScope>()
                    .HostNodes<CoverageNode>()
                    .Dependency<CoverageRule>(
                        row => row.ScopeId,
                        named
                            ? "CoverageRulesA"
                            : null));
        });
    }
}
