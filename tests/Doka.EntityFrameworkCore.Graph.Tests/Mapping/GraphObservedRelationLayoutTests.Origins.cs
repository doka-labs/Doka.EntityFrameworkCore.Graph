namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    private static IEnumerable<string> Origins(
        GraphObservedRelationLayout layout,
        IReadOnlyList<int> tuple
    ) => tuple.Select(index => layout.Fields[index].Origin.Name);

    private static object FieldShape(
        GraphWorksetDescriptor.AddressField field
    ) => (field.Origin.DeclaringType.Name, field.Origin.Name, field.Carrier.Name, field.Carrier.ClrType,
        field.Carrier.IsNullable, field.Carrier.Sentinel, field.Carrier.GetRelationalTypeMapping()
            .StoreType, field.Carrier.GetMaxLength(), field.Carrier.GetPrecision(), field.Carrier.GetScale(),
        field.Carrier.IsUnicode(), field.Carrier.IsFixedLength());

    private static void Configure(
        ModelBuilder model,
        string mode
    )
    {
        if (mode is "lookup")
        {
            ConfigureLookup(model);
        }
        else
        {
            ConfigureShared(model, optional: true);
        }
    }

    /// <summary>Declares real inherited alternate principal keys and a direct canonical target key.</summary>
    internal static void ConfigureLookup(
        ModelBuilder model
    )
    {
        ConfigureLookupTables(model);

        var key = GraphKey.Components(
            (LookupKey value) => new
            {
                value.Kind,
                value.Id,
            },
            value => new LookupKey(value.Kind, value.Id));

        model.HasGraph<LookupGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<LookupNode>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = (byte)7,
                    row.Id,
                }));

            graph.Edges<LookupEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static void ConfigureLookupTables(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<LookupBase>()
            .ToTable("ObservedPrincipals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LookupBase>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LookupBase>()
            .HasDiscriminator<string>("Kind")
            .HasValue<LookupBase>("base")
            .HasValue<LookupNode>("node");

        model
            .Entity<LookupBase>()
            .Property(row => row.AltA)
            .HasMaxLength(24)
            .IsFixedLength()
            .IsUnicode(false);

        model
            .Entity<LookupBase>()
            .HasAlternateKey(row => new
            {
                row.AltB,
                row.AltA,
            });

        model
            .Entity<LookupBase>()
            .HasAlternateKey(row => row.Id);

        model
            .Entity<LookupEdge>()
            .ToTable("ObservedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LookupEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LookupEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.FromB,
                row.FromA,
            })
            .HasPrincipalKey(row => new
            {
                row.AltB,
                row.AltA,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LookupEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureAliases(
        ModelBuilder model
    )
    {
        model
            .Entity<AliasOwner>()
            .ToTable("ObservedAliases")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasNode>()
            .ToTable("ObservedAliases")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasOwner>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasOwner>()
            .Property(row => row.Code)
            .HasColumnName("Code");

        model
            .Entity<AliasNode>()
            .Property(row => row.Code)
            .HasColumnName("Code");

        model
            .Entity<AliasOwner>()
            .Property(row => row.Alt)
            .HasColumnName("Alt");

        model
            .Entity<AliasNode>()
            .Property(row => row.Alt)
            .HasColumnName("Alt");

        model
            .Entity<AliasOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<AliasNode>(row => row.StorageId);

        model
            .Entity<AliasOwner>()
            .Navigation(row => row.Detail)
            .IsRequired();

        model
            .Entity<AliasEdge>()
            .ToTable("ObservedAliasEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromAlt)
            .HasPrincipalKey(row => row.Alt)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<AliasEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToAlt)
            .HasPrincipalKey(row => row.Alt)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<AliasGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<AliasOwner>(node => node.HasNodeKey(row => row.Code));
            graph.HostNodes<AliasNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<AliasEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static void ConfigureShared(
        ModelBuilder model,
        bool optional
    )
    {
        model
            .Entity<SharedOwner>()
            .ToTable("ObservedShared")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedNode>()
            .ToTable("ObservedShared")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedOwner>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<SharedNode>(row => row.StorageId);

        model
            .Entity<SharedOwner>()
            .Navigation(row => row.Detail)
            .IsRequired(!optional);

        model
            .Entity<SharedNode>()
            .Property(row => row.When)
            .HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero))
            .HasColumnType("bigint")
            .HasSentinel(new DateTimeOffset(638600000000000000L, TimeSpan.Zero));

        model
            .Entity<SharedEdge>()
            .ToTable("ObservedSharedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromWhen)
            .HasPrincipalKey(row => row.When)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<SharedEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToWhen)
            .HasPrincipalKey(row => row.When)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<SharedGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<SharedNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<SharedEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.ObservedRelation",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var type = assembly
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    /// <summary>Preserves a literal coordinate without inventing a principal source field.</summary>
    /// <param name="Kind">The fixed node kind.</param>
    /// <param name="Id">The logical node identity.</param>
    public readonly record struct LookupKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Selects a literal canonical node key and real alternate navigation keys.</summary>
    public sealed class LookupGraph : GraphAccess<long, LookupKey, long>;

    /// <summary>Declares inherited physical and alternate identities independently of canonical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class LookupBase
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the inherited canonical identity.</summary>
        public Guid Id { get; set; }

        /// <summary>Gets or sets the text alternate lookup coordinate.</summary>
        public string AltA { get; set; } = "";

        /// <summary>Gets or sets the first alternate lookup coordinate.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Provides one selected TPH occurrence with unrelated Host payload.</summary>
    public sealed class LookupNode : LookupBase
    {
        /// <summary>Gets or sets unrelated Host data.</summary>
        public string? Payload { get; init; }
    }
}
