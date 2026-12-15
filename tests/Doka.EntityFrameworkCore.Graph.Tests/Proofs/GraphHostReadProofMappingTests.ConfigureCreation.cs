namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    internal static void ConfigureCreation(
        ModelBuilder model,
        string mode,
        bool proofs = false,
        bool mixed = false
    )
    {
        ConfigureCreationTables(model);
        ConfigureCreationMode(model, mode);

        if (mode is "tph")
        {
            DeclareCreationGraph<DerivedCreationNode>(model, proofs);
        }
        else
        {
            DeclareCreationGraph<CreationNode>(model, proofs);
        }

        if (mixed)
        {
            ConfigureOtherCreationGraph(model);
        }
    }

    private static void ConfigureCreationTables(
        ModelBuilder model
    )
    {
        model
            .Entity<CreationScope>()
            .ToTable("CreationScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CreationScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .ToTable("CreationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<CreationNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.ClientId)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.Text)
            .HasMaxLength(64);
    }

    private static void ConfigureCreationMode(
        ModelBuilder model,
        string mode
    )
    {
        switch (mode)
        {
            case "literal":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired()
                    .HasDefaultValue("server-text");

                break;
            case "sql":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired()
                    .HasDefaultValueSql("'server-text'");

                break;
            case "required":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired();

                break;
            case "identity":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.StorageId)
                    .HasMySqlValueGenerationStrategy(MySqlValueGenerationStrategy.AutoIncrement);

                break;
            case "client-guid":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.ClientId)
                    .ValueGeneratedOnAdd();

                break;
            case "hilo":
                MySqlPropertyBuilderExtensions.UseHiLo(
                    model
                        .Entity<CreationNode>()
                        .Property(row => row.StorageId),
                    "CreationSequence");

                break;
            case "custom-on-add":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .ValueGeneratedOnAdd();

                break;
            case "computed":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .HasComputedColumnSql("1");

                break;
            case "ignored":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .Metadata
                    .SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);

                break;
            case "tph":
                model
                    .Entity<CreationNode>()
                    .HasDiscriminator<string>("NodeKind")
                    .HasValue<CreationNode>("base")
                    .HasValue<DerivedCreationNode>("leaf");

                break;
        }
    }

    private static void ConfigureOtherCreationGraph(
        ModelBuilder model
    )
    {
        model
            .Entity<OtherCreationNode>()
            .ToTable("OtherCreationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OtherCreationNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<OtherCreationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CreationScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<OtherCreationNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id));
        });
    }

    private static void DeclareCreationGraph<TNode>(
        ModelBuilder model,
        bool proofs
    )
        where TNode : CreationNode
    {
        model.HasGraph<CreationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CreationScope>(instance =>
            {
                instance.HasGraphKey(row => row.Id);

                if (proofs)
                {
                    // WHY: No-proof parity must exercise an actually unselected model-wide proof index.
                    instance
                        .HasVersion(row => row.Revision)
                        .HasIncarnation(row => row.Incarnation);
                }
            });

            graph.HostNodes<TNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id)
                .HasData(new GraphData<string?>("text"), data => data.Value(row => row.Text)));

            if (proofs)
            {
                graph.HasHostReadProof<long>(
                    "creation-coverage",
                    proof => proof
                        .FromInstance<CreationScope>()
                        .HostNodes<TNode>());
            }
        });
    }

    /// <summary>Names the graph independently of its host entity types.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageGraph : GraphAccess<long, long>;

    /// <summary>Names a graph with a complete composite domain.</summary>
    public sealed class CompositeCoverageGraph : GraphAccess<ScopeKey, long>;

    /// <summary>Uses the existing fixed mapped-value authority for every dependency write.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedValueCoverageGraph : GraphAccess<FamilyId, long>;

    /// <summary>Supplies one mapped writer projection for a composite domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeRule
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public Guid TenantId { get; set; }

        /// <summary>Gets or sets the source coordinate.</summary>
        public Guid SourceId { get; set; }
    }

    /// <summary>Owns the existing host instance proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageScope
    {
        /// <summary>Gets or sets the canonical domain identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host revision component.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the host lifetime component.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Supplies host participation governed by a relational dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageNode
    {
        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical graph scope.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the rules used by the existing source predicate.</summary>
        public List<CoverageRule> Rules { get; set; } = [];
    }

    /// <summary>Represents an explicitly declared relational writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageRule
    {
        /// <summary>Gets or sets the physical writer locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the single domain projection read before and after a write.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the scoped node foreign-key component.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets the actual admission condition.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets a conservatively covered host payload.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>Writes the same real dependency row through a distinct EF table-sharing entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageRuleAlias
    {
        /// <summary>Gets or sets the shared physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the shared graph-domain column.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Maps a single physical writer to two complete canonical instance domains.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MultiDomainRule
    {
        /// <summary>Gets or sets the physical writer locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first complete graph domain.</summary>
        public long SourceScopeId { get; set; }

        /// <summary>Gets or sets the second complete graph domain.</summary>
        public long TargetScopeId { get; set; }
    }

    /// <summary>Uses an already admitted mapped binary canonical fixed-key scalar.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StructuralFixedGraph : GraphAccess<byte[], long>;

    /// <summary>Supplies a covered mutable source with an independent physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundSourceNode
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected source predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an unconsumed host payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Writes shared source columns through a distinct actual EF entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundSourceNodeAlias
    {
        /// <summary>Gets or sets the shared physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the shared graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the shared selected predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the shared unconsumed payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Writes existing owner proof components through a shared actual EF entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundScopeAlias
    {
        /// <summary>Gets or sets the shared instance key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the shared Host version component.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the shared Host incarnation component.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Stores independent existing proof components on one physical owner row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentOwner
    {
        /// <summary>Gets or sets the common graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first graph's version.</summary>
        public long V1 { get; set; }

        /// <summary>Gets or sets the second graph's version.</summary>
        public long V2 { get; set; }

        /// <summary>Gets or sets the first graph's incarnation.</summary>
        public Guid I1 { get; set; }

        /// <summary>Gets or sets the second graph's incarnation.</summary>
        public Guid I2 { get; set; }
    }

    /// <summary>Maps independent proof columns through differently named actual alias slots.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentOwnerAlias
    {
        /// <summary>Gets or sets the shared domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first shared version.</summary>
        public long FirstRevision { get; set; }

        /// <summary>Gets or sets the second shared version.</summary>
        public long SecondRevision { get; set; }

        /// <summary>Gets or sets the first shared incarnation.</summary>
        public Guid FirstIncarnation { get; set; }

        /// <summary>Gets or sets the second shared incarnation.</summary>
        public Guid SecondIncarnation { get; set; }
    }

    /// <summary>Selects the first existing independent owner components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FirstOwnerGraph : GraphAccess<long, long>;

    /// <summary>Selects the second existing independent owner components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SecondOwnerGraph : GraphAccess<long, long>;

    /// <summary>Declares a global filter only on the actual EF inheritance root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public abstract class FilterBase
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the inherited participation input.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the actual derived host population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InheritedFilterNode : FilterBase
    {
        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Selects a source participating through an inherited EF filter.</summary>
    public sealed class InheritedFilterGraph : GraphAccess<long, long>;
}
