namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofEndpointDomainTests
{
    internal static void ConfigureDecimal(
        ModelBuilder model
    )
    {
        model
            .Entity<DecimalNode>()
            .ToTable("DomainDecimalNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DecimalNode>()
            .Property(row => row.Id)
            .HasPrecision(10, 3)
            .ValueGeneratedNever();

        model
            .Entity<DecimalEdge>()
            .ToTable("DomainDecimalEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DecimalEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DecimalEdge>()
            .Property(row => row.From)
            .HasPrecision(10, 2);

        model
            .Entity<DecimalEdge>()
            .Property(row => row.To)
            .HasPrecision(10, 3);

        model.HasGraph<DecimalGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<DecimalNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<DecimalEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Id > 0)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("DomainDecimalProofs")));
        });
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Holds one arranged endpoint pair, its stored proof row and the native resources it reads.</summary>
    private sealed record Endpoint(
        NativeDatabase Database,
        NativeContext Context,
        GraphSourceDescriptor Source,
        GraphPrivateProofSchema.Binding Binding,
        IProperty From,
        IProperty To,
        IProperty StoredFrom,
        IProperty StoredTo,
        object First,
        object Second,
        object NarrowedControl,
        Dictionary<IProperty, object?> ForwardValues
    );

    /// <summary>Uses direct native text endpoints with differing capacities.</summary>
    public sealed class StringGraph : GraphAccess<long, string>;

    /// <summary>Uses direct native decimal endpoints with differing scales.</summary>
    public sealed class DecimalGraph : GraphAccess<long, decimal>;

    /// <summary>Supplies native text graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StringNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public StringNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual native text identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Supplies native decimal graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DecimalNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public DecimalNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual native decimal identity.</summary>
        public decimal Id { get; set; }
    }

    /// <summary>Supplies the actual direct text endpoint fields.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StringEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public StringEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the smaller-capacity endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the larger-capacity endpoint.</summary>
        public string To { get; set; } = string.Empty;
    }

    /// <summary>Supplies the actual direct decimal endpoint fields.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DecimalEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public DecimalEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the two-place endpoint.</summary>
        public decimal From { get; set; }

        /// <summary>Gets or sets the three-place endpoint.</summary>
        public decimal To { get; set; }
    }
}
