namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks shared row composition without replacing backend codec or authority tests.</summary>
public sealed class GraphAdjacencyRowEncodingTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesItem1 = ["Item1"];
    private static readonly string[] s_namesItem2 = ["Item2"];

    /// <summary>Preserves logical identity and physical witnesses without overwriting the graph scope.</summary>
    [Fact]
    public void AddOriginalHeader_OriginalEncoding_PreservesScopeAndDistinctLogicalAndPhysicalCoordinates()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var reader = new Values(columns, probe);
        var decoder = columns.Original([columns.P("S0"), columns.P("W1")]);
        var values = new Dictionary<IProperty, object?> { [columns.P("S0")] = 7L };

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(values, true, null, null, decoder, reader);
        GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);

        // Assert
        Assert.Equal(7L, values[columns.P("S0")]);
        Assert.Equal(901L, values[columns.P("L0")]);
        Assert.Equal(902L, values[columns.P("L1")]);
        Assert.Equal(41L, values[columns.P("W1")]);
        Assert.Equal(4, values[columns.P("Source")]);
        Assert.Equal(1, probe.CanonicalReads);
        Assert.Equal(2, probe.PrincipalReads);
    }

    /// <summary>Keeps rebuild headers free of model-value copies of native original witnesses.</summary>
    [Fact]
    public void AddOriginalHeader_HeaderOnlyEncoding_DoesNotReadOriginalPrincipalValues()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var reader = new Values(columns, probe);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            false,
            null,
            null,
            columns.Original([columns.P("W0"), columns.P("W1")]),
            reader);

        // Assert
        Assert.Equal(4, values[columns.P("Source")]);
        Assert.False(values.ContainsKey(columns.P("W0")));
        Assert.Equal(0, probe.PrincipalReads);
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Uses compact identities without manufacturing a source witness or absent role column.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AddOriginalHeader_CompactHeader_RespectsLogicalOwnerAndOptionalReferenceColumns(
        bool named,
        bool referenceColumn
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            named,
            33,
            referenceColumn
                ? columns.P("Original")
                : null,
            null,
            new Values(columns, probe));

        // Assert
        Assert.Equal(referenceColumn, values.ContainsKey(columns.P("Original")));
        Assert.False(values.ContainsKey(columns.P("Source")));
        Assert.Equal(named, values.ContainsKey(columns.P("L0")));
        Assert.Equal(
            named
                ? 1
                : 0,
            probe.CanonicalReads);

        Assert.Equal(0, probe.PrincipalReads);
    }

    /// <summary>Copies physical anchors before filling only missing canonical endpoint coordinates.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void AddEndpoint_EndpointFallback_IsLazyAndPreservesPhysicalAnchorValues(
        bool completeAnchor,
        int canonicalReads
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([101L, 202L], 11L, 12L);
        var endpoint = columns.Endpoint(GraphAdjacencyEndpointSide.From, completeAnchor);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddEndpoint(values, endpoint, new Values(columns, probe));

        // Assert
        Assert.Equal(11L, values[columns.P("FromA")]);
        Assert.Equal(
            completeAnchor
                ? 12L
                : 202L,
            values[columns.P("FromB")]);

        Assert.Equal(canonicalReads, probe.CanonicalReads);
        Assert.Equal(
            completeAnchor
                ? 2
                : 1,
            probe.PrincipalReads);
    }

    /// <summary>Reverses physical and compact endpoints according to the same structural orientation.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void AddArc_ArcEncoding_ReversesBothEndpointRepresentations(
        bool compact,
        int orientation
    )
    {
        // Arrange
        var columns = new Columns();
        var from = new Probe([101L, 202L], 11L, 12L);
        var to = new Probe([303L, 404L], 31L, 32L);
        var arcs = GraphArcSet.Create(new GraphRules(GraphKind.Undirected), EdgeKind.Undirected, false);
        var values = new Dictionary<IProperty, object?>();
        var expectedFrom = compact switch
        {
            true when orientation == 0 => 17UL,
            true => 29UL,
            false when orientation == 0 => 11L,
            false => (object)31L,
        };

        var expectedTo = compact switch
        {
            true when orientation == 0 => 29UL,
            true => 17UL,
            false when orientation == 0 => 31L,
            false => (object)11L,
        };

        // Act
        GraphAdjacencyRowEncoding.AddArc(
            values,
            EdgeKind.Undirected,
            arcs,
            orientation,
            compact,
            17,
            29,
            new Values(columns, from),
            new Values(columns, to));

        // Assert
        Assert.Equal((byte)orientation, values[columns.P("Orientation")]);
        Assert.Equal((byte)EdgeKind.Undirected, values[columns.P("Kind")]);
        Assert.Equal(
            expectedFrom,
            values[columns.P(
                compact
                    ? "FromNode"
                    : "FromA")]);

        Assert.Equal(
            expectedTo,
            values[columns.P(
                compact
                    ? "ToNode"
                    : "ToA")]);

        Assert.Equal(
            compact
                ? 0
                : 1,
            from.CanonicalReads);

        Assert.Equal(
            compact
                ? 0
                : 1,
            to.CanonicalReads);
    }

    /// <summary>Rejects an absent orientation before adding any derived columns.</summary>
    [Fact]
    public void AddArc_InvalidOrientation_DoesNotPartiallyEncodeAnArc()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([101L, 202L], 11L, 12L);
        var arcs = GraphArcSet.Create(new GraphRules(GraphKind.Directed), EdgeKind.Directed, false);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddArc(
            values,
            EdgeKind.Directed,
            arcs,
            1,
            true,
            17,
            29,
            new Values(columns, probe),
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Empty(values);
        Assert.Equal(0, probe.PrincipalReads);
    }

    /// <summary>Keeps compact canonical bounds tied to the declared key rather than surplus row components.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AddCanonicalExact_StrictCanonicalEncoding_UsesTheDeclaredComponentCount(
        int componentCount
    )
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([901L, 902L], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();
        object?[] parts = [101L, 202L, 303L];

        // Act
        GraphAdjacencyRowEncoding.AddCanonicalExact(values, "L", componentCount, parts, new Values(columns, probe));

        // Assert
        Assert.Equal(componentCount, values.Count);
        Assert.Equal(101L, values[columns.P("L0")]);
        Assert.Equal(componentCount == 2, values.ContainsKey(columns.P("L1")));
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Retains strict duplicate-coordinate rejection for compact canonical maps.</summary>
    [Fact]
    public void AddCanonicalExact_StrictCanonicalEncoding_RejectsAPreexistingCoordinate()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?> { [columns.P("L0")] = -1L };

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            2,
            [101L, 202L],
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(-1L, values[columns.P("L0")]);
        Assert.False(values.ContainsKey(columns.P("L1")));
    }

    /// <summary>Does not silently shorten a declared key when its native component array is incomplete.</summary>
    [Fact]
    public void AddCanonicalExact_StrictCanonicalEncoding_RequiresEveryDeclaredComponent()
    {
        // Arrange
        var columns = new Columns();
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            2,
            [101L],
            new Values(columns, probe)));

        // Assert
        Assert.IsType<IndexOutOfRangeException>(error);
        Assert.Equal(101L, values[columns.P("L0")]);
        Assert.False(values.ContainsKey(columns.P("L1")));
    }

    /// <summary>Copies complete strict compact witnesses through the selected native principal reader.</summary>
    [Fact]
    public void AddWitnessExact_StrictWitnessEncoding_PreservesPrincipalOrderAndValues()
    {
        // Arrange
        var columns = new Columns();
        var decoder = columns.Original([columns.P("W0"), columns.P("W1")]);
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        GraphAdjacencyRowEncoding.AddWitnessExact(
            values,
            decoder.ScopedPrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            new Values(columns, probe));

        // Assert
        Assert.Equal(31L, values[columns.P("W0")]);
        Assert.Equal(41L, values[columns.P("W1")]);
        Assert.Equal(2, probe.PrincipalReads);
        Assert.Equal(0, probe.CanonicalReads);
    }

    /// <summary>Retains duplicate witness-coordinate rejection instead of silently collapsing a malformed
    /// tuple.</summary>
    [Fact]
    public void AddWitnessExact_StrictWitnessEncoding_RejectsDuplicateSelectedColumns()
    {
        // Arrange
        var columns = new Columns();
        var decoder = columns.Original([columns.P("W0"), columns.P("W0")]);
        var probe = new Probe([], 31L, 41L);
        var values = new Dictionary<IProperty, object?>();

        // Act
        var error = Record.Exception(() => GraphAdjacencyRowEncoding.AddWitnessExact(
            values,
            decoder.ScopedPrincipalTuple,
            decoder.WitnessTuple,
            decoder.PrincipalTable,
            new Values(columns, probe)));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Single(values);
        Assert.Equal(31L, values[columns.P("W0")]);
    }

    private sealed class Columns
    {
        private readonly GraphKeyDescriptor _key;
        private readonly IEntityType _metadata;
        private readonly StoreObjectIdentifier _table = StoreObjectIdentifier.Table("Principals");

        internal Columns()
        {
            var model = new ModelBuilder();
            var entity = model.Entity("Coordinates");
            string[] names =
            [
                "A", "B", "S0", "L0", "L1", "W0", "W1", "Source", "Original", "Kind",
                "Orientation", "FromNode", "ToNode", "FromA", "FromB", "ToA", "ToB",
            ];

            foreach (var name in names)
            {
                var type = name switch
                {
                    "Kind" or "Orientation" => typeof(byte),
                    "Source" => typeof(int),
                    "Original" or "FromNode" or "ToNode" => typeof(ulong),
                    _ => typeof(long),
                };

                entity.Property(type, name);
            }

            _metadata = (IEntityType)entity.Metadata;
            _key = new GraphKeyDescriptor(
                typeof((long, long)),
                [D(P("A")), D(P("B"))],
                null,
                null,
                null,
                canonicalPaths: [s_namesItem1, s_namesItem2]);
        }

        internal IProperty P(
            string name
        ) => _metadata.FindProperty(name)!;

        private static GraphPropertyDescriptor D(
            IProperty property
        ) => new(property, []);

        internal GraphAdjacencyOriginalDescriptor Original(
            IReadOnlyList<IProperty> witness
        ) => new(
            4,
            ["original"],
            _table,
            [],
            [],
            [],
            [D(P("A")), D(P("B"))],
            witness
                .Select(D)
                .ToArray());

        internal GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side,
            bool completeAnchor = false
        )
        {
            var prefix = side is GraphAdjacencyEndpointSide.From
                ? "From"
                : "To";

            return new GraphAdjacencyEndpointWitnessDescriptor(
                1,
                "node",
                _metadata.Name,
                _table,
                _key,
                completeAnchor
                    ? [D(P("A")), D(P("B"))]
                    : [D(P("A"))],
                completeAnchor
                    ? [D(P(prefix + "A")), D(P(prefix + "B"))]
                    : [D(P(prefix + "A"))],
                [D(P(prefix + "A")), D(P(prefix + "B"))],
                null,
                side);
        }
    }

    private sealed class Probe
    {
        public Probe(
            object?[] canonical,
            long first,
            long second
        )
        {
            Canonical = canonical;
            First = first;
            Second = second;
        }

        internal object?[] Canonical { get; }
        internal long First { get; }
        internal long Second { get; }
        internal int CanonicalReads { get; set; }
        internal int PrincipalReads { get; set; }
    }

    private readonly struct Values : IGraphAdjacencyEndpointValues
    {
        private readonly Columns _columns;
        private readonly Probe _probe;

        public Values(
            Columns columns,
            Probe probe
        )
        {
            _columns = columns;
            _probe = probe;
        }

        public IProperty Property(
            string name
        ) => _columns.P(name);

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public IProperty? FindProperty(
            string name
        ) => _columns.P(name);

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public IProperty? WitnessColumn(
            IProperty selected
        ) => selected;

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier table
        )
        {
            _probe.PrincipalReads++;

            return property.Name == "A"
                ? _probe.First
                : _probe.Second;
        }

        public object?[] CanonicalValues()
        {
            _probe.CanonicalReads++;

            return _probe.Canonical;
        }

        public GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side
        ) => _columns.Endpoint(side);
    }
}
