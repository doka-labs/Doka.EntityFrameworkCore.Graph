namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    /// <summary>Uses every selected native profile without changing the default server selection.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    /// <summary>Checks mutable original/current discriminator changes with and without the second successor.</summary>
    public static TheoryData<string, bool> Transitions => GraphHostProofSaveTests.Compositions;

    /// <summary>Exercises ordinary A-only insertion and deletion with a stable mapped discriminator.</summary>
    public static TheoryData<string, bool> Changes => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks generated and temporary discriminator inputs before native output capture.</summary>
    public static TheoryData<string, bool> Generated => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks actual generated output with an absent sibling graph owner.</summary>
    public static TheoryData<string, bool> GeneratedMissingOwners => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks three real writer states without creating an unrelated sibling graph owner.</summary>
    public static TheoryData<string, EntityState> MissingSiblingOwners
    {
        get
        {
            var values = new TheoryData<string, EntityState>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, EntityState.Modified);
                values.Add(target.Alias, EntityState.Added);
                values.Add(target.Alias, EntityState.Deleted);
            }

            return values;
        }
    }

    private static void ConfigureTph(
        ModelBuilder model,
        bool mutableDiscriminator
    )
    {
        ConfigureOwners(model);
        ConfigureTphRows(model, mutableDiscriminator);
        MapEdge<EdgeA>(model, "InheritanceEdgesA");
        MapEdge<EdgeB>(model, "InheritanceEdgesB");

        // WHY: The role fields belong to the mapped base, but A/B are disjoint native row
        // populations. Independent owners make a wrongly propagated sibling obligation observable.
        model.HasGraph<GraphA>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerA>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SourceA>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeA>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "A-proof",
                proof => proof
                    .FromInstance<OwnerA>()
                    .Nodes<SourceA>()
                    .Edges<EdgeA>());
        });

        model.HasGraph<GraphB>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerB>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SourceB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "B-proof",
                proof => proof
                    .FromInstance<OwnerB>()
                    .Nodes<SourceB>()
                    .Edges<EdgeB>());
        });
    }

    private static void ConfigureTphRows(
        ModelBuilder model,
        bool mutableDiscriminator
    )
    {
        model
            .Entity<SourceBase>()
            .ToTable("ActualTphRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SourceBase>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SourceBase>()
            .Property(row => row.Payload)
            .HasDefaultValue(0L);

        model
            .Entity<SourceBase>()
            .HasDiscriminator<string>(Discriminator)
            .HasValue<SourceA>("A")
            .HasValue<SourceB>("B");

        model
            .Entity<SourceBase>()
            .Property<string>(Discriminator)
            .HasMaxLength(1)
            .Metadata
            .SetAfterSaveBehavior(
                mutableDiscriminator
                    ? PropertySaveBehavior.Save
                    : PropertySaveBehavior.Throw);
    }

    private static void ConfigureGeneratedTph(
        ModelBuilder model
    )
    {
        ConfigureTph(model, mutableDiscriminator: true);
        model
            .Entity<SourceBase>()
            .ToTable(table => table.HasTrigger("InheritanceGeneratedKind"));

        var property = model
            .Entity<SourceBase>()
            .Property<string>(Discriminator)
            .HasDefaultValue("A")
            .ValueGeneratedOnAddOrUpdate()
            .Metadata;

        property.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        property.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
    }

    private static void ConfigureAliasTph(
        ModelBuilder model
    )
    {
        ConfigureTph(model, mutableDiscriminator: false);

        // WHY: The declared CLR labels differ, but the actual unicode_ci column compares
        // A/a equally. Scalar EF participation therefore affects both logical source queries.
        model
            .Entity<SourceBase>()
            .HasDiscriminator<string>(Discriminator)
            .HasValue<SourceB>("a");
    }

    private static void ConfigureSplit(
        ModelBuilder model
    )
    {
        ConfigureOwners(model);
        model
            .Entity<SplitPrincipal>()
            .ToTable("ActualSplitRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitAlias>()
            .ToTable("ActualSplitRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitAlias>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.GraphId)
            .HasColumnName("GraphId");

        model
            .Entity<SplitAlias>()
            .Property(row => row.GraphId)
            .HasColumnName("GraphId");

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<SplitAlias>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<SplitPrincipal>()
            .HasOne(row => row.Alias)
            .WithOne()
            .HasForeignKey<SplitAlias>(row => row.Id)
            .IsRequired();

        model
            .Entity<SplitPrincipal>()
            .Navigation(row => row.Alias)
            .IsRequired();

        MapEdge<EdgeB>(model, "InheritanceEdgesB");
        model.HasGraph<SplitGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerB>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SplitPrincipal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "split-proof",
                proof => proof
                    .FromInstance<OwnerB>()
                    .Nodes<SplitPrincipal>()
                    .Edges<EdgeB>());
        });
    }

    private static void ConfigureOwners(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<OwnerA>()
            .ToTable("InheritanceOwnerA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OwnerA>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        model
            .Entity<OwnerB>()
            .ToTable("InheritanceOwnerB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OwnerB>()
            .Property(row => row.Version)
            .HasMaxLength(80);
    }

    private static void MapEdge<TEdge>(
        ModelBuilder model,
        string table
    )
        where TEdge : class
    {
        model
            .Entity<TEdge>()
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey("Id");

        model
            .Entity<TEdge>()
            .Property<long>("Id")
            .ValueGeneratedNever();
    }

    private static async Task SeedTphAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A'),(22,7,1,'B')""",
            cancellationToken);
    }

    /// <summary>Declares the independently protected A population.</summary>
    public sealed class GraphA : GraphAccess<long, long, long>;

    /// <summary>Declares the independently protected B population.</summary>
    public sealed class GraphB : GraphAccess<long, long, long>;

    /// <summary>Declares the real table-split metadata control.</summary>
    public sealed class SplitGraph : GraphAccess<long, long, long>;

    /// <summary>Owns only A's opaque Host proof and stable lifetime.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerA
    {
        /// <summary>Gets or sets the complete graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-generated opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Owns only B's opaque Host proof and stable lifetime.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerB
    {
        /// <summary>Gets or sets the complete graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-generated opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Declares real inherited fields on the actual mapped TPH base.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public abstract class SourceBase
    {
        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the inherited mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the inherited participating-value field.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets unselected Host data whose update can generate the actual discriminator.</summary>
        public long Payload { get; set; }
    }

    /// <summary>Selects actual A discriminator rows.</summary>
    public sealed class SourceA : SourceBase;

    /// <summary>Selects actual B discriminator rows.</summary>
    public sealed class SourceB : SourceBase;

    /// <summary>Supplies A's independently mapped flat edge source.</summary>
    public sealed class EdgeA
    {
        /// <summary>Gets or sets its complete physical and canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target node.</summary>
        public long To { get; set; }
    }
}
