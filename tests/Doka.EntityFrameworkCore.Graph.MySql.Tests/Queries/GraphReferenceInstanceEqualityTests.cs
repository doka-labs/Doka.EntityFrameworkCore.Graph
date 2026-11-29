namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphReferenceInstanceEqualityTests
{
    [Fact]
    public void NodeKey_CompleteCompositeGraphKeys_AreAcceptedAcrossIndependentNativeBindings()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create(configure: NativeGraphDefinitions.ConfigureComposite);
        using var second = GraphReferenceTestContexts.Create(configure: NativeGraphDefinitions.ConfigureComposite);
        var firstScope = first
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(7, 9));

        var secondScope = second
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(7, 9));

        var node = new NodeReference<NativeScopeKey, NativeNodeKey>(firstScope.Reference, new NativeNodeKey(1, "node"));

        // Act
        var actual = secondScope.NodeKey(node);

        // Assert
        Assert.Equal(new NativeNodeKey(1, "node"), actual);
        Assert.Equal(firstScope.Reference, secondScope.Reference);
        Assert.NotSame(firstScope.Reference.Domain, secondScope.Reference.Domain);
        Assert.Equal(firstScope.Reference.Domain, secondScope.Reference.Domain);
    }

    [Theory]
    [InlineData(8, 9)]
    [InlineData(7, 10)]
    public void NodeKey_EveryComponentOfACompositeInstanceKey_ParticipatesInCompatibility(
        long tenant,
        long graph
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(configure: NativeGraphDefinitions.ConfigureComposite);
        var access = context.Graph<NativeCompositeGraph>();
        var local = access.InGraph(new NativeScopeKey(7, 9));
        var foreign = access.InGraph(new NativeScopeKey(tenant, graph));
        var node = new NodeReference<NativeScopeKey, NativeNodeKey>(foreign.Reference, new NativeNodeKey(1, "node"));

        // Act
        var error = Assert.Throws<ArgumentException>(() => local.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
    }

    [Fact]
    public void NodeKey_NativeInstanceEquality_UsesConvertersStructuralBytesAndVirtualCoordinatesTogether()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create(configure: ConfigureComponents);
        using var second = GraphReferenceTestContexts.Create(configure: ConfigureComponents);
        var left = new ComponentScopeKey(17, new ReferenceCode("alpha"), [1, 2, 3]);
        var right = new ComponentScopeKey(17, new ReferenceCode("ALPHA"), [1, 2, 3]);
        var firstScope = first
            .Graph<ComponentReferenceGraph>()
            .InGraph(left);

        var secondScope = second
            .Graph<ComponentReferenceGraph>()
            .InGraph(right);

        var node = new NodeReference<ComponentScopeKey, long>(firstScope.Reference, 41);
        var provider = new MySqlGraphReferenceProvider();
        var comparison = provider.GetGraphReferenceComparison<ComponentScopeKey>(
            GraphModelMapping.Get(first.Model, typeof(ComponentReferenceGraph)));

        var comparer = GraphReference.CreateComparer(comparison.QualifiedComparer!);

        // Act
        var actual = secondScope.NodeKey(node);
        var same = comparer.Equals(firstScope.Reference, secondScope.Reference);
        var firstHash = comparer.GetHashCode(firstScope.Reference);
        var secondHash = comparer.GetHashCode(secondScope.Reference);

        // Assert
        Assert.Equal(41, actual);
        Assert.NotEqual(left, right);
        Assert.True(same);
        Assert.Equal(firstHash, secondHash);
        Assert.NotSame(left.Token, right.Token);
    }

    [Theory]
    [InlineData("literal")]
    [InlineData("converted")]
    [InlineData("binary")]
    public void NodeKey_LiteralConvertedAndBinaryInstance_CoordinatesEachRejectADistinctKey(
        string coordinate
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(configure: ConfigureComponents);
        var access = context.Graph<ComponentReferenceGraph>();
        var local = access.InGraph(new ComponentScopeKey(17, new ReferenceCode("alpha"), [1, 2, 3]));
        var other = new ComponentScopeKey(
            coordinate is "literal"
                ? 18
                : 17,
            new ReferenceCode(
                coordinate is "converted"
                    ? "beta"
                    : "ALPHA"),
            coordinate is "binary"
                ? [1, 2, 4]
                : [1, 2, 3]);

        var node = new NodeReference<ComponentScopeKey, long>(
            access.InGraph(other)
                .Reference,
            41);

        // Act
        var error = Assert.Throws<ArgumentException>(() => local.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
    }

    [Fact]
    public void NodeKey_GenuineFixedInstanceWithoutMappedGraphColumns_UsesItsExplicitLogicalKey()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create(configure: ConfigureFixed);
        using var second = GraphReferenceTestContexts.Create(configure: ConfigureFixed);
        var local = first
            .Graph<FixedReferenceGraph>()
            .InGraph(new FixedReferenceKey(7));

        var other = second
            .Graph<FixedReferenceGraph>()
            .InGraph(new FixedReferenceKey(7));

        var node = new NodeReference<FixedReferenceKey, long>(other.Reference, 11);

        // Act
        var actual = local.NodeKey(node);

        // Assert
        Assert.Equal(11, actual);
        Assert.Equal(local.Reference, other.Reference);
        Assert.All(local.Binding.Descriptor.Sources, source => Assert.Null(source.GraphKey));
    }

    [Fact]
    public void InGraph_ADifferentFixedInstanceKey_IsRejectedByTheExistingAccessContract()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(configure: ConfigureFixed);
        var access = context.Graph<FixedReferenceGraph>();

        // Act
        var error = Assert.Throws<ArgumentException>(() => access.InGraph(new FixedReferenceKey(8)));

        // Assert
        Assert.Equal("key", error.ParamName);
    }

    [Fact]
    public void GetGraphReferenceComparison_MissingQualifiedKeyType_DoesNotFallBackToClrEquality()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var descriptor = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding
            .Descriptor;

        var provider = new MySqlGraphReferenceProvider();

        // Act
        var error = Assert.Throws<GraphMappingException>(() => provider.GetGraphReferenceComparison<Guid>(descriptor));

        // Assert
        Assert.Contains("complete instance-key", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_ExecutionBinding_RejectsRelativeAndForeignCompleteDomains(
        bool foreign
    )
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create();
        using var second = GraphReferenceTestContexts.Create("Server=127.0.0.1;Database=Other;");
        var scope = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var graph = foreign
            ? second
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Reference
            : new GraphReference<long>(7);

        // Act
        var error = Assert.Throws<ArgumentException>(() => new GraphExecutionBinding<long>(scope.Binding, graph, null));

        // Assert
        Assert.Equal("graph", error.ParamName);
    }

    private static void ConfigureComponents(
        ModelBuilder model
    )
    {
        model
            .Entity<ComponentInstance>()
            .ToTable("ReferenceInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Code,
                row.Token,
            });

        model
            .Entity<ComponentNode>()
            .ToTable("ReferenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ComponentEdge>()
            .ToTable("ReferenceEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        ConfigureCode(
            model
                .Entity<ComponentInstance>()
                .Property(row => row.Code));

        ConfigureCode(
            model
                .Entity<ComponentNode>()
                .Property(row => row.GraphCode));

        ConfigureCode(
            model
                .Entity<ComponentEdge>()
                .Property(row => row.GraphCode));

        model
            .Entity<ComponentInstance>()
            .Property(row => row.Token)
            .HasMaxLength(16);

        model
            .Entity<ComponentNode>()
            .Property(row => row.GraphToken)
            .HasMaxLength(16);

        model
            .Entity<ComponentEdge>()
            .Property(row => row.GraphToken)
            .HasMaxLength(16);

        var shape = GraphKey.Components(
            (ComponentScopeKey key) => new ComponentScopeKey(key.Kind, key.Code, key.Token),
            parts => new ComponentScopeKey(parts.Kind, parts.Code, parts.Token));

        model.HasGraph<ComponentReferenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<ComponentInstance>(source => source.HasGraphKey(
                shape,
                row => new ComponentScopeKey(17, row.Code, row.Token)));

            graph.Nodes<ComponentNode>(source => source
                .HasGraphKey(
                    shape,
                    row => new ComponentScopeKey(17, row.GraphCode, row.GraphToken))
                .HasNodeKey(row => row.Id));

            graph.Edges<ComponentEdge>(source => source
                .HasGraphKey(
                    shape,
                    row => new ComponentScopeKey(17, row.GraphCode, row.GraphToken))
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureCode(
        PropertyBuilder<ReferenceCode> property
    )
    {
        property
            .HasConversion<ReferenceCodeConverter>()
            .HasMaxLength(32)
            .UseCollation("utf8mb4_bin");

        // WHY: This declares the native PAD SPACE contract on provider strings, after VO conversion.
        property.Metadata.SetProviderValueComparer(
            new ValueComparer<string?>(
                (first, second) => first == second
                    || (first != null
                        && second != null
                        && first.TrimEnd(' ') == second.TrimEnd(' ')),
                value => value == null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(value.TrimEnd(' ')),
                value => value));
    }

    private static void ConfigureFixed(
        ModelBuilder model
    )
    {
        model
            .Entity<FixedReferenceNode>()
            .ToTable("FixedReferenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FixedReferenceEdge>()
            .ToTable("FixedReferenceEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FromId,
                row.ToId,
            });

        model.HasGraph<FixedReferenceGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(new FixedReferenceKey(7));

            graph.Nodes<FixedReferenceNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<FixedReferenceEdge>(edge => edge
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    /// <summary>Includes a virtual coordinate, converted value and structurally compared binary coordinate.</summary>
    public readonly record struct ComponentScopeKey(
        int Kind,
        ReferenceCode Code,
        byte[] Token
    );

    /// <summary>Retains case-sensitive CLR semantics before its explicit native conversion.</summary>
    public readonly record struct ReferenceCode(string Value);

    /// <summary>Identifies the sole logical instance without introducing a graph column.</summary>

    // WHY: Graph compares graph keys by record value equality, which reads this value.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    public readonly record struct FixedReferenceKey(int Value);

    /// <summary>Maps both case spellings to the same stored instance code.</summary>
    public sealed class ReferenceCodeConverter : ValueConverter<ReferenceCode, string>
    {
        /// <summary>Creates the context-free native conversion used by every graph-key source.</summary>
        public ReferenceCodeConverter()
            : base(value => value.Value.ToUpperInvariant(), value => new ReferenceCode(value)) { }
    }

    /// <summary>Declares the complete mixed-component instance identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ComponentReferenceGraph : GraphAccess<ComponentScopeKey, long>;

    /// <summary>Declares a genuine fixed logical graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedReferenceGraph : GraphAccess<FixedReferenceKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComponentInstance
    {
        public ReferenceCode Code { get; set; }
        public byte[] Token { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComponentNode
    {
        public long Id { get; set; }
        public ReferenceCode GraphCode { get; set; }
        public byte[] GraphToken { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComponentEdge
    {
        public long Id { get; set; }
        public ReferenceCode GraphCode { get; set; }
        public byte[] GraphToken { get; set; } = [];
        public long FromId { get; set; }
        public long ToId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FixedReferenceNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FixedReferenceEdge
    {
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
