namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks finite physical-address metadata without opening a database.</summary>
public sealed partial class GraphAddressCarrierModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesL0P0P1P2 = ["L0", "P0", "P1", "P2"];
    private static readonly string[] s_namesStorageIdFromIdTo = ["StorageId", "From", "Id", "To"];

    internal static void ConfigureTph(
        ModelBuilder model
    )
    {
        model
            .Entity<TphBase>()
            .ToTable("AddressHierarchy")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TphBase>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<TphBase>()
            .HasDiscriminator<string>("Kind")
            .HasValue<TphBase>("base")
            .HasValue<TphLeaf>("leaf");

        model
            .Entity<TphLeaf>()
            .Property(row => row.Code)
            .HasSentinel(-9);

        model.HasGraph<TphGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<TphLeaf>(node => node
                .HasNodeKey(row => row.Code)
                .WhereSource(row => row.Code > 0));
        });
    }

    /// <summary>Separates a virtual literal's primitive codec from a same-CLR physical locator codec.</summary>
    internal static void ConfigureLiteralCodec(
        ModelBuilder model
    )
    {
        model
            .Entity<LiteralCodecNode>()
            .ToTable("AddressLiteralCodecs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LiteralCodecNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasConversion(
                value => (byte)(value + 1),
                value => (byte)(value - 1));

        var key = GraphKey.Components(
            (LiteralCodecKey value) => new
            {
                value.Kind,
                value.Id,
            },
            value => new LiteralCodecKey(value.Kind, value.Id));

        model.HasGraph<LiteralCodecGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<LiteralCodecNode>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = (byte)0,
                    row.Id,
                }));
        });
    }

    /// <summary>Builds either a narrow legacy locator or a complete PK-only origin tuple.</summary>
    internal static void ConfigureLegacy(
        ModelBuilder model,
        bool completePk
    )
    {
        ConfigureScalar(model);

        if (completePk)
        {
            model
                .Entity<AddressEdge>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.From,
                    row.Id,
                    row.To,
                });
        }
    }

    /// <summary>Captures the genuine legacy query shape before normal qualification and publication.</summary>
    internal static void ConfigureLegacyConventions(
        ModelConfigurationBuilder conventions
    )
    {
        // WHY: A legacy model predates the new derived fields. Removing them after capture
        // would correctly test later-convention drift rather than legacy binding compatibility.
        conventions.Conventions.Remove<GraphModelCaptureConvention>();
        conventions.Conventions.Add(_ => new MappingFinalizingProbe(RemoveNewAddressMetadata));
        conventions.Conventions.Add(services => new GraphModelCaptureConvention(
            services.GetRequiredService<IEnumerable<IGraphProviderModelPolicy>>(),
            services.GetRequiredService<ITypeMappingSource>()));
    }

    /// <summary>Retains a genuine legacy Edge shape without unrelated new Address rows or fields.</summary>
    private static void RemoveNewAddressMetadata(
        IConventionModel model
    )
    {
        var prefix = GraphWorksetDescriptor.Name(typeof(AddressGraph).FullName!) + ":Address:";
        var nodeName = prefix + GraphWorksetDescriptor.Name(typeof(AddressNode).FullName!);
        var edge = model.FindEntityType(prefix + GraphWorksetDescriptor.Name(typeof(AddressEdge).FullName!))!;
        model.RemoveEntityType(model.FindEntityType(nodeName)!);

        foreach (var property in edge
            .GetProperties()
            .Where(property =>
                property.Name.StartsWith('P'))
            .ToArray())
        {
            edge.RemoveProperty(property);
        }

        var previous = edge.FindProperty("L0")!;
        var mapping = ((IProperty)previous).GetRelationalTypeMapping();
        edge.RemoveProperty(previous);
        var legacy = edge.AddIndexerProperty("L0", previous.ClrType)!;
        legacy.SetIsNullable(false);
        legacy.SetValueGenerated(ValueGenerated.Never);
        legacy.SetColumnType(mapping.StoreType);
        ((IMutableProperty)legacy).SetTypeMapping(mapping);
    }

    /// <summary>Builds a real optional shared-table dependent without altering its Host property types.</summary>
    internal static void ConfigureOptional(
        ModelBuilder model,
        bool optional
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<OptionalOwner>()
            .ToTable("AddressShared")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OptionalDetail>()
            .ToTable("AddressShared")
            .HasKey(row => row.Id);

        model
            .Entity<OptionalOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OptionalDetail>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OptionalOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<OptionalDetail>(row => row.Id);

        model
            .Entity<OptionalOwner>()
            .Navigation(row => row.Detail)
            .IsRequired(!optional);

        model
            .Entity<OptionalDetail>()
            .Property(row => row.Code)
            .HasSentinel(-17);

        model
            .Entity<OptionalDetail>()
            .Property(row => row.When)
            .HasConversion(
                value => value.UtcTicks,
                value => new DateTimeOffset(value, TimeSpan.Zero))
            .HasColumnType("bigint")
            .HasSentinel(new DateTimeOffset(638600000000000000L, TimeSpan.Zero));

        model.HasGraph<OptionalGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<OptionalDetail>(node => node
                .HasNodeKey(row => row.Code)
                .HasVersion(row => row.When)
                .HasIncarnation(row => row.Token)
                .WhereSource(row => row.Code > 0));
        });
    }

    /// <summary>Declares separate physical and logical identities with model-only Host payload.</summary>
    internal static void ConfigureScalar(
        ModelBuilder model
    )
    {
        model
            .Entity<AddressNode>()
            .ToTable("AddressNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AddressNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AddressEdge>()
            .ToTable("AddressEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AddressEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasSentinel(37L);

        model.HasGraph<AddressGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<AddressNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<AddressEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    /// <summary>Selects a separate physical locator and logical node/edge identity.</summary>
    public sealed class AddressGraph : GraphAccess<long, long, long>;

    /// <summary>Provides graph identity and unrelated Host payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AddressNode
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the logical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets unrelated model-only data.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Provides named edge identity and direct endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AddressEdge
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the named edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target identity.</summary>
        public long To { get; set; }
    }

    /// <summary>Selects model-valued proof fields on an optional shared dependent.</summary>
    public sealed class OptionalGraph : GraphAccess<long, int>;

    /// <summary>Owns the physical table independently of dependent participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalOwner
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the optional dependent.</summary>
        public OptionalDetail? Detail { get; set; }
    }

    /// <summary>Preserves required model properties whose native shared columns can be nullable.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalDetail
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets a required model key.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets an explicitly converted model proof stamp.</summary>
        public DateTimeOffset When { get; set; }

        /// <summary>Gets or sets the model incarnation.</summary>
        public Guid Token { get; set; }

        /// <summary>Gets or sets unrelated model-only payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Selects one actual TPH leaf.</summary>
    public sealed class TphGraph : GraphAccess<long, int>;

    /// <summary>Defines the shared physical TPH locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class TphBase
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public int Id { get; set; }
    }

    /// <summary>Defines a required model field stored in a physically nullable shared column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TphLeaf : TphBase
    {
        /// <summary>Gets or sets the leaf's logical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Preserves a virtual kind independently of the mapped logical identity.</summary>
    /// <param name="Kind">The canonical resource kind.</param>
    /// <param name="Id">The actual logical identity.</param>
    public readonly record struct LiteralCodecKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Selects the virtual component transport.</summary>
    public sealed class LiteralCodecGraph : GraphAccess<long, LiteralCodecKey>;

    /// <summary>Defines a same-CLR physical locator with a different actual native codec.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralCodecNode
    {
        /// <summary>Gets or sets the converted physical identity.</summary>
        public byte StorageId { get; set; }

        /// <summary>Gets or sets the unconverted logical identity.</summary>
        public Guid Id { get; set; }
    }
}
