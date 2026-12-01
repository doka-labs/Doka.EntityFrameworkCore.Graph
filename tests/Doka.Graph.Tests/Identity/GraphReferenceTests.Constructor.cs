namespace Doka.Graph.Tests;

public sealed partial class GraphReferenceTests
{
    [Fact]
    public void Constructor_GraphReferenceConstructor_RejectsNullKey()
    {
        // Arrange
        string? key = null;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new GraphReference<string>(key!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
    }

    [Fact]
    public void Constructor_NodeAddress_RetainsBothGraphAndCompleteNodeKey()
    {
        // Arrange
        var graph = new GraphReference<int>(13);
        var key = (Kind: "group", LocalId: 42);

        // Act
        var reference = new NodeReference<int, (string Kind, int LocalId)>(graph, key);

        // Assert
        Assert.Equal(graph, reference.Graph);
        Assert.Equal(key, reference.Key);
    }

    [Fact]
    public void Constructor_NodeConstructor_RejectsUninitializedReferenceTypeGraphKey()
    {
        // Arrange
        var graph = default(GraphReference<string>);

        // Act
        var error = Record.Exception(() => new NodeReference<string, int>(graph, 17));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Constructor_NodeReferenceConstructor_RejectsNullKey()
    {
        // Arrange
        var graph = new GraphReference<int>(3);
        string? key = null;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new NodeReference<int, string>(graph, key!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
    }

    [Fact]
    public void Constructor_SimpleKey_PreservesSuppliedEndpointRepresentation()
    {
        // Arrange
        var first = (7, 3);
        var second = (1, 9);

        // Act
        var key = new SimpleEdgeKey<(int, int)>(first, second, EdgeKind.Undirected);

        // Assert
        Assert.Equal(first, key.First);
        Assert.Equal(second, key.Second);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Constructor_SimpleKey_RejectsUnknownKind(
        int rawKind
    )
    {
        // Arrange
        var kind = (EdgeKind)rawKind;

        // Act
        var error = Record.Exception(() => new SimpleEdgeKey<int>(1, 2, kind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(null, "target", "first")]
    [InlineData("source", null, "second")]
    public void Constructor_SimpleKeyConstructor_RejectsNullEndpoint(
        string? first,
        string? second,
        string parameterName
    )
    {
        // Arrange
        const EdgeKind kind = EdgeKind.Directed;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new SimpleEdgeKey<string>(first!, second!, kind));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(parameterName, nullError.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Constructor_EdgeReference_RejectsUnknownKind(
        int rawKind
    )
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        var error = Record.Exception(() => new EdgeReference<int, int, long>(graph, 19, 1, 2, (EdgeKind)rawKind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(null, "source", "target", "key")]
    [InlineData("edge", null, "target", "source")]
    [InlineData("edge", "source", null, "target")]
    public void Constructor_EdgeReferenceConstructor_RejectsNullKeyOrEndpoint(
        string? key,
        string? source,
        string? target,
        string parameterName
    )
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new EdgeReference<int, string, string>(
            graph,
            key!,
            source!,
            target!,
            EdgeKind.Directed));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(parameterName, nullError.ParamName);
    }

    [Fact]
    public void Constructor_EdgeReference_PreservesCompleteObservedDescription()
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        var reference = new EdgeReference<int, int, long>(graph, 19, 5, 7, EdgeKind.Undirected);

        // Assert
        Assert.Equal(graph, reference.Graph);
        Assert.Equal(19, reference.Key);
        Assert.Equal(5, reference.Source);
        Assert.Equal(7, reference.Target);
        Assert.Equal(EdgeKind.Undirected, reference.Kind);
    }

    [Fact]
    public void Constructor_ManualNodeAndEdgeAddresses_ShareTheirSuppliedCompleteGraphDomain()
    {
        // Arrange
        var domain = Domain();
        var graph = new GraphReference<int>(domain, 7);

        // Act
        var node = new NodeReference<int, int>(graph, 42);
        var edge = new EdgeReference<int, int, long>(graph, 19, 1, 2, EdgeKind.Directed);

        // Assert
        Assert.Same(domain, graph.Domain);
        Assert.Same(domain, node.Graph.Domain);
        Assert.Same(domain, edge.Graph.Domain);
        Assert.Equal(graph, node.Graph);
        Assert.Equal(graph, edge.Graph);
    }

    [Fact]
    public void Constructor_ExplicitKey_ReuseCreatesARelativeLocalValueWithoutForeignDomain()
    {
        // Arrange
        var foreign = new GraphReference<(int Tenant, int Source)>(Domain(), (3, 9));

        // Act
        var local = new GraphReference<(int Tenant, int Source)>(foreign.Key);

        // Assert
        Assert.Equal((3, 9), local.Key);
        Assert.Null(local.Domain);
        Assert.NotEqual(foreign, local);
    }

    [Fact]
    public void Constructor_NonTcpAddressData_DoesNotInventADatabaseOrPortRequirementInCore()
    {
        // Arrange
        var address = new GraphStoreAddress(1, "file-provider", "file", "graph.db", null, string.Empty);

        // Act
        var domain = new GraphReferenceDomain("memberships", address);

        // Assert
        Assert.Equal(address, domain.StoreAddress);
        Assert.Equal("memberships", domain.DefinitionIdentity);
        Assert.Null(domain.StoreAddress.Port);
        Assert.Equal(string.Empty, domain.StoreAddress.Database);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Constructor_StoreAddress_RejectsAnUninitializedFormat(
        int format
    )
    {
        // Arrange
        const string? provider = "provider";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(format, provider, "tcp", "db", 3306, "graph"));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("format", rangeError.ParamName);
    }

    [Theory]
    [InlineData(0, "provider")]
    [InlineData(1, "transport")]
    [InlineData(2, "endpoint")]
    [InlineData(3, "database")]
    public void Constructor_StoreAddress_RejectsNullRequiredCoordinates(
        int coordinate,
        string expectedParameter
    )
    {
        // Arrange
        var provider = coordinate is 0
            ? null
            : "provider";

        var transport = coordinate is 1
            ? null
            : "tcp";

        var endpoint = coordinate is 2
            ? null
            : "db";

        var database = coordinate is 3
            ? null
            : "graph";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(1, provider!, transport!, endpoint!, 3306, database!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(expectedParameter, nullError.ParamName);
    }

    [Theory]
    [InlineData(0, "", "provider")]
    [InlineData(0, " ", "provider")]
    [InlineData(1, "", "transport")]
    [InlineData(1, " ", "transport")]
    [InlineData(2, "", "endpoint")]
    [InlineData(2, " ", "endpoint")]
    public void Constructor_StoreAddress_RejectsBlankNamespaceCoordinatesWithoutNormalizingThem(
        int coordinate,
        string value,
        string expectedParameter
    )
    {
        // Arrange
        var provider = coordinate is 0
            ? value
            : "provider";

        var transport = coordinate is 1
            ? value
            : "tcp";

        var endpoint = coordinate is 2
            ? value
            : "db";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(1, provider, transport, endpoint, 3306, "graph"));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error);
        Assert.Equal(expectedParameter, argumentError.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_CompleteDomain_RejectsMissingDefinitionIdentity(
        string? definition
    )
    {
        // Arrange
        var address = Address();

        // Act
        var error = Record.Exception(() => new GraphReferenceDomain(definition!, address));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error, exactMatch: false);
        Assert.Equal("definitionIdentity", argumentError.ParamName);
    }

    [Fact]
    public void Constructor_CompleteDomain_RejectsAnUninitializedStoreValue()
    {
        // Arrange
        var address = default(GraphStoreAddress);

        // Act
        var error = Record.Exception(() => new GraphReferenceDomain("memberships", address));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error);
        Assert.Equal("storeAddress", argumentError.ParamName);
    }

    [Fact]
    public void Constructor_BoundGraphConstructor_RejectsNullDomain()
    {
        // Arrange
        GraphReferenceDomain? domain = null;

        // Act
        var error = Record.Exception(() => new GraphReference<int>(domain!, 7));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("domain", nullError.ParamName);
    }

    [Fact]
    public void Constructor_BoundGraphConstructor_RetainsNullKeyValidation()
    {
        // Arrange
        var domain = Domain();

        // Act
        var error = Record.Exception(() => new GraphReference<string>(domain, null!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
    }
}
