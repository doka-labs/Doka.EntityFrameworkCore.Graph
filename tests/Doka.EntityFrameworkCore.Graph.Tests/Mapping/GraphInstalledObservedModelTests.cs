namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks migration-managed observed storage without opening a database.</summary>
public sealed partial class GraphInstalledObservedModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesL0 = ["L0"];
    private static readonly string[] s_namesOperationId = ["OperationId"];
    private static readonly string[] s_namesOperationIdSequence = ["OperationId", "Sequence"];
    private static readonly string[] s_namesP0 = ["P0"];

    private static GraphInstalledObservedLayout Installed(
        GraphModelDescriptor definition
    )
    {
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        return definition.Workset.InstalledObserved(
            GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!));
    }

    private static object FieldShape(
        IProperty field
    ) => (field.Name, field.GetColumnName(), field.ClrType, field.IsNullable, field.GetMaxLength(), field
        .GetRelationalTypeMapping()
        .StoreType, field.ValueGenerated);

    private static string IndexShape(
        IIndex index
    ) => string.Join(",", index.Properties.Select(field => field.Name)) + ":" + index.IsUnique;

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.InstalledObserved",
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
            .Single(value => typeof(IModel).IsAssignableFrom(value)
                && value.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static void Configure(
        ModelBuilder model,
        bool installed,
        string mode,
        bool unused = false
    )
    {
        ConfigureInstalledTables(model);
        ConfigureInstalledVariant(model, mode, unused);
        DeclareInstalledGraph(model, installed, mode, unused);
    }

    private static void ConfigureInstalledTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Node>()
            .ToTable("InstalledNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Edge>()
            .ToTable("InstalledEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Edge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Edge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<Edge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureInstalledVariant(
        ModelBuilder model,
        string mode,
        bool unused
    )
    {
        if (mode is not "plain")
        {
            model
                .Entity<Node>()
                .Property(row => row.Stamp)
                .HasColumnType("timestamp(6)")
                .ValueGeneratedNever();
        }

        if (mode is "nullable-timestamp")
        {
            model
                .Entity<SharedOwner>()
                .ToTable("InstalledNodes")
                .HasKey(row => row.StorageId);

            model
                .Entity<SharedOwner>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<SharedOwner>()
                .HasOne(row => row.Detail)
                .WithOne()
                .HasForeignKey<Node>(row => row.StorageId);

            model
                .Entity<SharedOwner>()
                .Navigation(row => row.Detail)
                .IsRequired(false);
        }

        if (unused)
        {
            model
                .Entity<UnusedNode>()
                .ToTable("UnusedInstalledNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<UnusedNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();
        }
    }

    private static void DeclareInstalledGraph(
        ModelBuilder model,
        bool installed,
        string mode,
        bool unused
    )
    {
        model.HasGraph<InstalledGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Code);

                if (mode is not "plain")
                {
                    node.HasVersion(row => row.Stamp);
                }
            });

            graph.Edges<Edge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (unused)
            {
                graph.HostNodes<UnusedNode>(node => node.HasNodeKey(row => row.Code));
            }

            if (installed)
            {
                graph.UseInstalledWorksets("IW");
            }
        });
    }

    private static void ConfigureWide(
        ModelBuilder model
    )
    {
        model
            .Entity<WideNode>()
            .ToTable("WideInstalledNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<WideNode>()
            .Property(row => row.StorageId)
            .HasMaxLength(3072)
            .HasColumnType("varbinary(3072)");

        model
            .Entity<WideEdge>()
            .ToTable("WideInstalledEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WideEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<WideEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<WideEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<WideGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<WideNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<WideEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            graph.UseInstalledWorksets("WideIW");
        });
    }

    /// <summary>Uses real principal joins without configured private proofs or literal coordinates.</summary>
    public sealed class InstalledGraph : GraphAccess<long, int, long>;

    /// <summary>Provides physical and canonical identities plus an optional consumed timestamp role.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the nonunique canonical identity.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the optional version role.</summary>
        public DateTime Stamp { get; set; }
    }

    /// <summary>References actual principals through their physical primary keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        /// <summary>Gets or sets physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the physical source reference.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the physical target reference.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public Node From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public Node To { get; set; } = null!;
    }

    /// <summary>Owns a real optional table-sharing principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedOwner
    {
        /// <summary>Gets or sets shared physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the optional dependent.</summary>
        public Node? Detail { get; set; }
    }

    /// <summary>Provides an unrelated declared population which needs no observed sibling.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnusedNode
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets canonical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Selects a maximal full source tuple without operation-prefix narrowing.</summary>
    public sealed class WideGraph : GraphAccess<long, int, long>;

    /// <summary>Stores a complete 3072-byte physical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideNode
    {
        /// <summary>Gets or sets complete physical identity.</summary>
        public byte[] StorageId { get; set; } = [];

        /// <summary>Gets or sets canonical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Uses narrow incoming keys while the observed source retains its complete wide physical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideEdge
    {
        /// <summary>Gets or sets named edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the narrow source lookup.</summary>
        public int FromId { get; set; }

        /// <summary>Gets or sets the narrow target lookup.</summary>
        public int ToId { get; set; }

        /// <summary>Gets or sets source navigation.</summary>
        public WideNode From { get; set; } = null!;

        /// <summary>Gets or sets target navigation.</summary>
        public WideNode To { get; set; } = null!;
    }
}
