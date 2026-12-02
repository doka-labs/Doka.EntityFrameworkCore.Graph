namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    private static void Costs(
        EdgeBuilder<ValueEdge> edge,
        string scenario
    )
    {
        if (scenario is "cost-signed")
        {
            edge.Costs(GraphCosts.SignedInt64("signed"), cost => cost.Read(row => -(row.Cost ?? 0)));

            return;
        }

        if (scenario is "cost-decimal-negative")
        {
            edge.Costs(GraphCosts.Decimal("decimal"), cost => cost.Read(row => -row.DecimalCost!.Value));

            return;
        }

        if (scenario is "cost-decimal-zero")
        {
            edge.Costs(GraphCosts.Decimal("decimal-zero"), cost => cost.Read(row => row.DecimalCost!.Value - 1.25m));

            return;
        }

        if (scenario is "cost-decimal-signed")
        {
            edge.Costs(GraphCosts.SignedDecimal("decimal-signed"), cost => cost.Read(row => -row.DecimalCost!.Value));

            return;
        }

        if (scenario is "cost-long-negative" or "cost-page-cap")
        {
            edge.Costs(
                GraphCosts.Int64("actual-read"),
                cost => cost
                    .Read(row => -row.Cost!.Value)
                    .WriteTo(row => row.WriteCost));

            return;
        }

        if (scenario is "cost-missing")
        {
            edge.Costs(GraphCosts.Int64("missing"), cost => cost.Read(row => row.Cost!.Value));

            return;
        }

        edge.Costs(
            GraphCosts.Int64("first"),
            cost => cost.Read(row => scenario == "cost-zero"
                ? 0
                : row.Cost ?? 0));

        if (scenario is "cost-two-roles")
        {
            edge.Costs(GraphCosts.Int64("second"), cost => cost.Read(row => -row.Cost!.Value));
        }
    }

    private static void ConfigureWindow<T>(
        ModelBuilder model,
        string table
    )
        where T : ValueWindow
    {
        model
            .Entity<T>()
            .HasBaseType((Type?)null)
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<T>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (typeof(T) == typeof(ValueExclusion))
        {
            model
                .Entity<T>()
                .Ignore(row => row.Edge);
        }
        else
        {
            model
                .Entity<T>()
                .Property(row => row.Edge)
                .HasMaxLength(96)
                .IsRequired();

            model
                .Entity<T>()
                .Ignore(row => row.Rule);
        }
    }

    private static void ConfigureSection<T>(
        ModelBuilder model,
        string table
    )
        where T : ValueSection
    {
        model
            .Entity<T>()
            .HasBaseType((Type?)null)
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<T>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<T>()
            .Property(row => row.Edge)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<T>()
            .Ignore(row => row.Rule);
    }

    private static void Section<T>(
        GraphDurationRowBuilder<T> section
    )
        where T : ValueSection => section
        .HasGraphKey(row => row.GraphId)
        .HasEdgeKey(row => row.Edge)
        .HasWindow(row => row.Start, row => row.End)
        .HasKind(row => row.Kind)
        .HasBaseDuration(row => row.Duration)
        .HasLinearOrigin(row => row.Origin)
        .HasLinearRate(row => row.Change, row => row.Elapsed);

    /// <summary>Uses native scoped independent original identities for configured value inspection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueGraph : GraphAccess<long, int, string>;

    /// <summary>Uses complete structural identities in a mixed graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueGraph : GraphAccess<long, int>;

    /// <summary>Uses the Core simple-key value as an independent named multigraph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedSimpleValueGraph : GraphAccess<long, int, SimpleEdgeKey<int>>;

    /// <summary>Uses complete composite graph and converted original owner identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueGraph : GraphAccess<ValueScopeKey, int, ValueCompositeEdgeKey>;

    /// <summary>Identifies a graph by both native coordinates.</summary>
    /// <param name="Tenant">The native tenant coordinate.</param>
    /// <param name="Graph">The native graph coordinate.</param>
    public readonly record struct ValueScopeKey(
        int Tenant,
        int Graph
    );

    /// <summary>Preserves a converted model atom independently of native CI equality.</summary>
    /// <param name="Value">The actual spelling retained by the model.</param>
    public readonly record struct ValueCode(string Value);

    /// <summary>Identifies an original by both native owner coordinates.</summary>
    /// <param name="Class">The native owner class.</param>
    /// <param name="Code">The converted CI owner atom.</param>
    public readonly record struct ValueCompositeEdgeKey(
        int Class,
        ValueCode Code
    );

    /// <summary>Supplies actual composite graph population storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }
    }

    /// <summary>Supplies nodes in a complete composite scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }
    }

    /// <summary>Supplies a complete converted original owner and source participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical locator.</summary>
        public int Storage { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }

        /// <summary>Gets or sets the first canonical owner coordinate.</summary>
        public int Class { get; set; }

        /// <summary>Gets or sets the converted canonical owner coordinate.</summary>
        public ValueCode Code { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets native parent participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies an auxiliary complete owner tuple with logical converter-observable bad bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }

        /// <summary>Gets or sets the first native owner coordinate.</summary>
        public int Class { get; set; }

        /// <summary>Gets or sets the converted native owner coordinate.</summary>
        public ValueCode Code { get; set; }

        /// <summary>Gets or sets the stored inclusive boundary.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the converted exclusive boundary.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies the structural native owner of a simple auxiliary row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public SimpleValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the declared native discriminator.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets the independent named key, unrelated to the actual edge endpoints.</summary>
        public SimpleEdgeKey<int> NamedKey { get; set; }
    }

    /// <summary>Supplies atomic or complete tuple owner storage with converter-observable invalid bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public SimpleValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the opaque converted complete owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets the first explicit native endpoint.</summary>
        public int First { get; set; }

        /// <summary>Gets or sets the second explicit native endpoint.</summary>
        public int Second { get; set; }

        /// <summary>Gets or sets the explicit structural kind coordinate.</summary>
        public EdgeKind Direction { get; set; }

        /// <summary>Gets or sets the stored inclusive boundary.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the converted exclusive boundary.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies actual graph-instance storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the instance key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies structural nodes and independent journey read inputs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scalar read input.</summary>
        public long TransferTicks { get; set; }

        /// <summary>Gets or sets the optional scalar read input.</summary>
        public long? WaitTicks { get; set; }
    }
}
