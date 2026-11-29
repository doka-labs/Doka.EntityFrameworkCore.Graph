namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks generated-model parity when host pre-conventions convert long, bool and Guid properties.</summary>
public sealed class GraphWorksetConventionParityTests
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

    /// <summary>Checks native snapshot schema for converted host values and private operational properties.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GenerateSnapshot_NativeSnapshot_PreservesConvertedHostSchemaAndPrivateTypesWithoutPhantomDiff(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = GraphWorksetConventionTests.CreateContext(database);
        await GraphWorksetConventionTests.SeedAsync(ordinary, cancellationToken);
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var runtime = ordinary.Model;
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(runtime, typeof(GraphWorksetConventionTests.ConventionGraph));

        // Act
        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot(
                "Doka.Graph.NativeConventions.Generated",
                typeof(GraphWorksetConventionTests.ConventionContext),
                "ConventionSnapshot",
                design);

        var compilation = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["ConventionSnapshot.cs"] = source,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var snapshotType = compilation
            .Load()
            .GetType("Doka.Graph.NativeConventions.Generated.ConventionSnapshot")!;

        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var restored = ordinary
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        await using var repeated = GraphWorksetConventionTests.CreateContext(database);
        var repeatedDesign = repeated.GetService<IDesignTimeModel>()
            .Model;

        var repeatedDifferences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), repeatedDesign.GetRelationalModel());

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Empty(differences);
        Assert.Empty(repeatedDifferences);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            PrivateProviderShape(runtime, descriptor.Workset),
            PrivateProviderShape(restored, descriptor.Workset));

        AssertConventionMappings(runtime, descriptor.Workset);
        AssertConventionMappings(design, descriptor.Workset);
        AssertSnapshotProviderMappings(restored, descriptor.Workset);
        Assert.Equal(
            s_expectedStringConventionEdgesConventionGraphsConventionNodes,
            restored
                .GetEntityTypes()
                .Select(entity => entity.GetTableName())
                .OfType<string>()
                .Order(StringComparer.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Executes public recursive answers and the bounded native frontier through real UseModel.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GenerateModel_Compiled_UseModelPreservesHostRoundTripNativeHeaderAndNumericFrontierContinuation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = GraphWorksetConventionTests.CreateContext(database);
        await GraphWorksetConventionTests.SeedAsync(ordinary, cancellationToken);
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var runtime = ordinary.Model;
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(runtime, typeof(GraphWorksetConventionTests.ConventionGraph));
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(GraphWorksetConventionTests.ConventionContext),
            ModelNamespace = "Doka.Graph.NativeConventions.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        using var observation = database.Probe.Observe();

        // Act
        var source = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            source.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var compiledModel = (IModel)generatedType
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = GraphWorksetConventionTests.CreateContext(database, compiledModel);
        await using var transaction = await compiled.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var stored = await compiled
            .Set<GraphWorksetConventionTests.ConventionNode>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 12, cancellationToken);

        var graph = compiled
            .Graph<GraphWorksetConventionTests.ConventionGraph>()
            .InGraph(7)
            .Structural();

        var reachable = await graph.CanReachAsync(1, 12, cancellationToken);
        var unreachable = await graph.CanReachAsync(12, 1, cancellationToken);
        var frontier = await GraphWorksetConventionTests.ReadFrontierAsync(compiled, cancellationToken);
        var compiledDescriptor = GraphModelMapping.Get(
            compiled.Model,
            typeof(GraphWorksetConventionTests.ConventionGraph));

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Same(compiledModel, compiled.Model);
        Assert.Equal(
            runtime.FindAnnotation("Doka:Graph:Manifest")!.Value,
            compiledModel.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(descriptor.Identity, compiledDescriptor.Identity);
        Assert.Equal(
            PrivateProviderShape(runtime, descriptor.Workset),
            PrivateProviderShape(compiledModel, descriptor.Workset));

        AssertConventionMappings(compiledModel, descriptor.Workset);
        Assert.Equal(7, stored.GraphId);
        Assert.Equal(12, stored.Id);
        Assert.True(stored.Enabled);
        Assert.Equal(new Guid("00112233-4455-6677-8899-aabbccddeeff"), stored.HostToken);
        Assert.True(reachable);
        Assert.False(unreachable);
        Assert.Equal(new long[] { 1 }, frontier.Seed);
        Assert.True(frontier.SeedExhausted);
        Assert.Equal(11, frontier.Added);
        Assert.True(frontier.Advanced);
        Assert.Equal(
            new long[]
            {
                2,
                3,
                4,
                5,
                6,
                7,
                8,
                9,
                10,
                11,
                12,
            },
            frontier.Nodes);

        Assert.Equal(
            new (long, long)[]
            {
                (2, 3),
                (4, 5),
                (6, 7),
                (8, 9),
                (10, 11),
                (12, 12),
            },
            frontier.Sequences);

        Assert.True(frontier.Exhausted);
        Assert.Equal(0, frontier.RetainedRecords);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "WITH RECURSIVE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "CREATE TEMPORARY TABLE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "DROP TEMPORARY TABLE",
                StringComparison.OrdinalIgnoreCase));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, compiled.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            compiled.Database.GetDbConnection()
                .State);

        Assert.Empty(compiled.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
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
        var result = new List<string>();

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
