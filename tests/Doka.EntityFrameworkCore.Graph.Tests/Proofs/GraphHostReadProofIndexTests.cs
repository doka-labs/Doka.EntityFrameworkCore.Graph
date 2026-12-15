namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks that finite proof ranges own qualified, reusable native domain access paths.</summary>
public sealed partial class GraphHostReadProofIndexTests
{
    private static void Configure(
        ModelBuilder model,
        string mode
    )
    {
        model
            .Entity<Scope>()
            .ToTable("IndexProofScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Scope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("IndexProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Rule>()
            .ToTable("IndexProofRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (mode is "converted")
        {
            model
                .Entity<Scope>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");

            model
                .Entity<Node>()
                .Property(row => row.ScopeId)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");

            model
                .Entity<Rule>()
                .Property(row => row.ScopeId)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");
        }

        if (mode is "shadow")
        {
            model
                .Entity<Rule>()
                .Property<long>("ShadowScope");
        }

        if (mode is "existing")
        {
            model
                .Entity<Rule>()
                .HasIndex(row => new
                {
                    row.ScopeId,
                    row.Id,
                })
                .HasDatabaseName("HostDomain");
        }

        if (mode is "unrelated")
        {
            model
                .Entity<Rule>()
                .HasIndex(row => new
                {
                    row.Value,
                    row.ScopeId,
                })
                .HasDatabaseName("HostUnrelated");
        }

        model.HasGraph<ProofGraph>(graph => ConfigureGraph(graph, mode));

        if (mode is "shared")
        {
            model.HasGraph<OtherProofGraph>(graph => ConfigureGraph(graph, mode));
        }
    }

    private static void ConfigureGraph<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string mode
    )
        where TGraph : GraphAccess<long, long>, new()
    {
        graph.IsDirected();

        if (mode is "fixed")
        {
            graph.FixedInstance(7L);
            graph.HostNodes<Node>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proofs => proofs
                .Version()
                .Incarnation()
                .ToTable("IndexProofTokens"));

            graph.HasHostReadProof<long>(
                "all-writes",
                proof => proof
                    .FromPrivateInstance()
                    .HostNodes<Node>()
                    .FixedDependency<Rule>());

            return;
        }

        graph.Instances<Scope>(source => source
            .HasGraphKey(row => row.Id)
            .HasVersion(row => row.Revision)
            .HasIncarnation(row => row.Incarnation));

        graph.HostNodes<Node>(node => node
            .HasGraphKey(row => row.ScopeId)
            .HasNodeKey(row => row.Id));

        graph.HasHostReadProof<long>(
            "all-writes",
            proof =>
            {
                proof
                    .FromInstance<Scope>()
                    .HostNodes<Node>();

                if (mode is "shadow")
                {
                    proof.Dependency<Rule>(row => EF.Property<long>(row, "ShadowScope"));
                }
                else
                {
                    proof.Dependency<Rule>(row => row.ScopeId);
                }
            });
    }

    private static void ConfigureComposite(
        ModelBuilder model,
        bool reverse
    )
    {
        ConfigureCompositeTables(model, reverse);

        var shape = GraphKey.Components(
            (Domain key) => new
            {
                key.TenantId,
                key.ScopeId,
            },
            parts => new Domain(parts.TenantId, parts.ScopeId));

        model.HasGraph<CompositeGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeScope>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.TenantId,
                        row.ScopeId,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node => node
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.TenantId,
                        row.ScopeId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<Domain>(
                "all-writes",
                proof => proof
                    .FromInstance<CompositeScope>()
                    .HostNodes<CompositeNode>()
                    .DependencyComponents(
                        shape,
                        (CompositeRule row) => new
                        {
                            row.TenantId,
                            row.ScopeId,
                        }));
        });
    }

    private static void ConfigureCompositeTables(
        ModelBuilder model,
        bool reverse
    )
    {
        model
            .Entity<CompositeScope>()
            .ToTable("IndexCompositeScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.ScopeId,
            });

        model
            .Entity<CompositeRule>()
            .ToTable("IndexCompositeRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .ToTable("IndexCompositeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (reverse)
        {
            model
                .Entity<CompositeRule>()
                .HasIndex(row => new
                {
                    row.ScopeId,
                    row.TenantId,
                    row.Id,
                })
                .HasDatabaseName("HostCompositeDomain");
        }
        else
        {
            model
                .Entity<CompositeRule>()
                .HasIndex(row => new
                {
                    row.TenantId,
                    row.ScopeId,
                    row.Id,
                })
                .HasDatabaseName("HostCompositeDomain");
        }
    }

    /// <summary>Identifies the first independently bound finite proof graph.</summary>
    public sealed class ProofGraph : GraphAccess<long, long>;

    /// <summary>Identifies another definition sharing one native dependency path.</summary>
    public sealed class OtherProofGraph : GraphAccess<long, long>;

    /// <summary>Identifies a complete composite proof domain.</summary>
    public sealed class CompositeGraph : GraphAccess<Domain, long>;

    /// <summary>Preserves the semantic position of both domain coordinates.</summary>
    public readonly record struct Domain(
        long TenantId,
        long ScopeId
    );

    /// <summary>Owns the existing mapped proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the canonical instance identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its Host-managed version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets its Host-managed lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides an existing selected node source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical instance domain.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Provides an unrelated physical writer root with no automatic foreign-key index.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets its physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its explicit writer domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets unrelated Host data.</summary>
        public long Value { get; set; }
    }

    /// <summary>Owns complete composite instance proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeScope
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets its Host-managed version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets its Host-managed lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides a complete composite writer domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeRule
    {
        /// <summary>Gets or sets its physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets its local graph coordinate.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Provides a selected node population independently of the explicit dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets its physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets its local graph coordinate.</summary>
        public long ScopeId { get; set; }
    }
}
