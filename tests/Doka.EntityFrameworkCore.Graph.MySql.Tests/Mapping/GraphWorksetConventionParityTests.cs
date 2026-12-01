namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks generated-model parity when host pre-conventions convert long, bool and Guid properties.</summary>
public sealed partial class GraphWorksetConventionParityTests
{
    private static readonly string[] s_expectedStringConventionEdgesConventionGraphsConventionNodes =
        ["ConventionEdges", "ConventionGraphs", "ConventionNodes"];

    private static readonly string[] s_expectedStringEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExist =
    [
        "EndpointIntegrityValid",
        "GraphExists",
        "Reachable",
        "SourceExists",
        "TargetExists",
    ];

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly's independently owned native databases.</summary>
    /// <param name="fixture">The owner of each selected native database.</param>
    public GraphWorksetConventionParityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static void AssertConventionMappings(
        IModel model,
        GraphWorksetDescriptor workset
    )
    {
        var host = model.FindEntityType(typeof(GraphWorksetConventionTests.ConventionNode).FullName!)!;
        var node = model.FindEntityType(workset.NodeEntityName)!;
        var graphConverter = Assert.IsType<ValueConverter>(
            host
                .FindProperty(nameof(GraphWorksetConventionTests.ConventionNode.GraphId))!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var nodeConverter = Assert.IsType<ValueConverter>(
            host
                .FindProperty(nameof(GraphWorksetConventionTests.ConventionNode.Id))!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var booleanConverter = Assert.IsType<ValueConverter>(
            host
                .FindProperty(nameof(GraphWorksetConventionTests.ConventionNode.Enabled))!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var guidConverter = Assert.IsType<ValueConverter>(
            host
                .FindProperty(nameof(GraphWorksetConventionTests.ConventionNode.HostToken))!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var graphAddressConverter = Assert.IsType<ValueConverter>(
            node
                .FindProperty("G0")!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var nodeAddressConverter = Assert.IsType<ValueConverter>(
            node
                .FindProperty("K0")!
                .GetTypeMapping()
                .Converter,
            exactMatch: false);

        var token = new Guid("00112233-4455-6677-8899-aabbccddeeff");

        Assert.Equal(typeof(long), graphConverter.ModelClrType);
        Assert.Equal(typeof(long), nodeConverter.ModelClrType);
        Assert.Equal(typeof(bool), booleanConverter.ModelClrType);
        Assert.Equal(typeof(Guid), guidConverter.ModelClrType);
        Assert.Equal(typeof(string), graphConverter.ProviderClrType);
        Assert.Equal(typeof(string), nodeConverter.ProviderClrType);
        Assert.Equal(typeof(string), booleanConverter.ProviderClrType);
        Assert.Equal(typeof(string), guidConverter.ProviderClrType);
        Assert.Equal("7", graphConverter.ConvertToProvider(7L));
        Assert.Equal(7L, graphConverter.ConvertFromProvider("7"));
        Assert.Equal("12", nodeConverter.ConvertToProvider(12L));
        Assert.Equal(12L, nodeConverter.ConvertFromProvider("12"));
        Assert.Equal("YES", booleanConverter.ConvertToProvider(true));
        Assert.Equal("NO", booleanConverter.ConvertToProvider(false));
        Assert.True(Assert.IsType<bool>(booleanConverter.ConvertFromProvider("YES")));
        Assert.False(Assert.IsType<bool>(booleanConverter.ConvertFromProvider("NO")));
        Assert.Equal("host:00112233445566778899aabbccddeeff", guidConverter.ConvertToProvider(token));
        Assert.Equal(token, guidConverter.ConvertFromProvider("host:00112233445566778899aabbccddeeff"));
        Assert.Equal(typeof(long), graphAddressConverter.ModelClrType);
        Assert.Equal(typeof(long), nodeAddressConverter.ModelClrType);
        Assert.Equal(typeof(string), graphAddressConverter.ProviderClrType);
        Assert.Equal(typeof(string), nodeAddressConverter.ProviderClrType);
        Assert.Equal("7", graphAddressConverter.ConvertToProvider(7L));
        Assert.Equal(7L, graphAddressConverter.ConvertFromProvider("7"));
        Assert.Equal("12", nodeAddressConverter.ConvertToProvider(12L));
        Assert.Equal(12L, nodeAddressConverter.ConvertFromProvider("12"));

        AssertPrivateOperationalMappings(model, workset);
    }

    private static void AssertSnapshotProviderMappings(
        IModel model,
        GraphWorksetDescriptor workset
    )
    {
        // WHY: Native EF snapshots describe provider CLR properties, not executable host converter bindings.
        var host = model.FindEntityType(typeof(GraphWorksetConventionTests.ConventionNode).FullName!)!;
        var node = model.FindEntityType(workset.NodeEntityName)!;

        foreach (var name in new[] { "GraphId", "Id", "Enabled", "HostToken" })
        {
            Assert.Equal(typeof(string), ProviderType(host.FindProperty(name)!));
        }

        Assert.Equal(typeof(string), ProviderType(node.FindProperty("G0")!));
        Assert.Equal(typeof(string), ProviderType(node.FindProperty("K0")!));
        AssertPrivateOperationalMappings(model, workset);
    }

    private static void AssertPrivateOperationalMappings(
        IModel model,
        GraphWorksetDescriptor workset
    )
    {
        var node = model.FindEntityType(workset.NodeEntityName)!;
        var header = model.FindEntityType(workset.HeaderEntityName)!;

        Assert.Equal(typeof(long), node.FindProperty("Sequence")!.ClrType);
        Assert.Equal(typeof(Guid), node.FindProperty("OperationId")!.ClrType);
        Assert.Equal(typeof(long), ProviderType(node.FindProperty("Sequence")!));
        Assert.Equal(typeof(Guid), ProviderType(node.FindProperty("OperationId")!));
        Assert.Equal(
            s_expectedStringEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExist,
            header
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), property.ClrType));
        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), ProviderType(property)));
        Assert.Null(header.FindPrimaryKey());
        Assert.Empty(header.GetKeys());
        Assert.Null(header.GetTableName());
        Assert.Null(header.GetViewName());
        Assert.Null(node.FindPrimaryKey());
        Assert.Empty(node.GetKeys());
        Assert.Null(node.GetTableName());
        Assert.Null(node.GetViewName());
    }

    private static Type ProviderType(
        IProperty property
    ) => property.GetTypeMapping()
            .Converter?.ProviderClrType
        ?? property.ClrType;

    private static string[] PrivateProviderShape(
        IModel model,
        GraphWorksetDescriptor workset
    )
    {
        List<string> result = [];

        foreach (var name in new[] { workset.HeaderEntityName, workset.NodeEntityName })
        {
            var entity = model.FindEntityType(name)!;
            result.Add(name + ":table:" + entity.GetTableName() + ":view:" + entity.GetViewName());

            // WHY: Append each mapped property beside its owning table/view record in the convention signature.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var property in entity.GetProperties())
            {
                result.Add(
                    name
                    + ":"
                    + property.Name
                    + ":"
                    + ProviderType(property)
                        .FullName
                    + ":"
                    + property.GetColumnType()
                    + ":"
                    + property.IsNullable
                    + ":"
                    + property.GetMaxLength());
            }
        }

        return result
            .Order(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
