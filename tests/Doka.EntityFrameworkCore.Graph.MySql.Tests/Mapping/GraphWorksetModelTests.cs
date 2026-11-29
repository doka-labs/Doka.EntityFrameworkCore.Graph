namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphWorksetModelTests
{
    private static readonly string[] s_expectedStringEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExist =
    [
        "EndpointIntegrityValid",
        "GraphExists",
        "Reachable",
        "SourceExists",
        "TargetExists",
    ];

    private static readonly string[] s_expectedStringG0G1K0K1OperationIdSequence =
    [
        "G0",
        "G1",
        "K0",
        "K1",
        "OperationId",
        "Sequence",
    ];

    private static readonly string[] s_expectedStringOperationIdG0G1 = ["OperationId", "G0", "G1"];

    private static readonly string[] s_expectedStringOperationIdG0G1K0K1 =
    [
        "OperationId",
        "G0",
        "G1",
        "K0",
        "K1",
    ];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphWorksetModelTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string, bool> WorksetProfiles
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(WorksetProfiles))]
    public async Task
        GenerateSnapshot_NativeSchemaSnapshotAndCompiledBindings_PreserveQueryRootsAndExplicitInstalledTables(
            string target,
            bool installed
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? NativeGraphDefinitions.ConfigureInstalledComposite
                : NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var ordinary = database.CreateContext();
        await using var services = DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.NativeAcceptance.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var scopeKey = new NativeScopeKey(1, 7);
        var sourceKey = new NativeNodeKey(2, "a");
        var targetKey = new NativeNodeKey(9, "b");

        var runtime = ordinary.Model;
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        // Act
        var snapshotSource = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("Doka.Graph.NativeAcceptance.Generated", typeof(NativeContext), "NativeSnapshot", design);

        var snapshotResult = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Snapshot.cs"] = snapshotSource,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var snapshotType = snapshotResult
            .Load()
            .GetType("Doka.Graph.NativeAcceptance.Generated.NativeSnapshot")!;

        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var restored = ordinary
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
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

        await using var compiled = database.CreateContext(model: compiledModel);
        var ordinaryDescriptor = GraphModelMapping.Get(runtime, typeof(NativeCompositeGraph));
        var compiledScope = compiled
            .Graph<NativeCompositeGraph>()
            .InGraph(scopeKey)
            .Structural();

        var compiledDescriptor = GraphModelMapping.Get(compiled.Model, typeof(NativeCompositeGraph));
        bool ordinaryAnswer;
        string[] nativeFacts;

        // WHY: Installed cleanup retains its host transaction; finish that unit before the next workspace writer.
        await using (var ordinaryTransaction = await ordinary.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            ordinaryAnswer = await ordinary
                .Graph<NativeCompositeGraph>()
                .InGraph(scopeKey)
                .Structural()
                .CanReachAsync(sourceKey, targetKey, cancellationToken);

            nativeFacts = await ReadNativeSchemaAsync(ordinary, cancellationToken);
            await ordinaryTransaction.RollbackAsync(cancellationToken);
        }

        bool compiledAnswer;

        await using (var compiledTransaction = await compiled.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            compiledAnswer = await compiledScope.CanReachAsync(sourceKey, targetKey, cancellationToken);
            await compiledTransaction.RollbackAsync(cancellationToken);
        }

        await using var repeated = database.CreateContext();
        var repeatedModel = repeated.GetService<IDesignTimeModel>()
            .Model;

        var repeatedDifferences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), repeatedModel.GetRelationalModel());

        _output.WriteLine(string.Join(Environment.NewLine, nativeFacts));
        _output.WriteLine(
            "Snapshot compiler exit="
            + snapshotResult.ExitCode
            + "; compiled model exit="
            + compilation.ExitCode);

        // Assert
        Assert.Equal(0, snapshotResult.ExitCode);
        Assert.Equal(0, compilation.ExitCode);
        Assert.Empty(differences);
        Assert.Empty(repeatedDifferences);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            runtime.FindAnnotation("Doka:Graph:Manifest")!.Value,
            compiledModel.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(DesignNativeFacts(design), DesignNativeFacts(restored));
        Assert.Equal(WorksetShape(runtime), WorksetShape(compiledModel));
        Assert.Equal(WorksetShape(runtime, physicalSnapshot: true), WorksetShape(restored));
        Assert.Equal(ordinaryDescriptor.Identity, compiledDescriptor.Identity);
        Assert.Equal(
            ordinaryDescriptor.Sources.Select(item => item.Metadata.Name),
            compiledDescriptor.Sources.Select(item => item.Metadata.Name));

        Assert.True(ordinaryAnswer);
        Assert.True(compiledAnswer);
        Assert.Same(compiledModel, compiled.Model);
        Assert.Contains("T|CompositeGraphs|InnoDB", nativeFacts);
        Assert.Contains("T|CompositeNodes|InnoDB", nativeFacts);
        Assert.Contains("T|CompositeEdges|InnoDB", nativeFacts);
        Assert.DoesNotContain(nativeFacts, fact => fact.Contains("Doka.Graph.Workset.", StringComparison.Ordinal));
        var helpers = runtime
            .GetEntityTypes()
            .Where(entity => entity.Name.StartsWith(
                "Doka.Graph.Workset.",
                StringComparison.Ordinal))
            .ToArray();

        var header = Assert.Single(helpers, entity => entity.Name.EndsWith(":Header", StringComparison.Ordinal));
        Assert.Null(header.FindPrimaryKey());
        Assert.Empty(header.GetKeys());
        Assert.Null(header.GetTableName());
        Assert.Null(header.GetViewName());
        Assert.Equal(
            s_expectedStringEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExist,
            header
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), property.ClrType));
        var node = Assert.Single(helpers, entity => entity.Name.EndsWith(":Node", StringComparison.Ordinal));
        Assert.Null(node.FindPrimaryKey());
        Assert.Empty(node.GetKeys());
        Assert.Null(node.GetTableName());
        Assert.Null(node.GetViewName());
        Assert.Equal(
            s_expectedStringG0G1K0K1OperationIdSequence,
            node
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        if (installed)
        {
            AssertInstalledSchema(design, nativeFacts);
        }
        else
        {
            Assert.Equal(3, nativeFacts.Count(fact => fact.StartsWith("T|", StringComparison.Ordinal)));
            Assert.DoesNotContain(helpers, entity => entity.Name.EndsWith(":Owner", StringComparison.Ordinal));
            Assert.DoesNotContain(nativeFacts, fact => fact.Contains("NativeWork", StringComparison.Ordinal));
        }
    }

    private static void AssertInstalledSchema(
        IModel model,
        IReadOnlyList<string> native
    )
    {
        var owner = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "NativeWorkOwner");

        Assert.Equal(
            s_expectedStringOperationIdG0G1,
            owner.FindPrimaryKey()!.Properties.Select(property =>
                property.Name));

        Assert.Contains("I|NativeWorkOwner|0|OperationId,G0,G1", native);

        foreach (var role in new[] { "Visited", "Current", "Next" })
        {
            var table = "NativeWork" + role;
            var entity = model
                .GetEntityTypes()
                .Single(item => item.GetTableName() == table);

            Assert.Equal(
                s_expectedStringOperationIdG0G1K0K1,
                entity.FindPrimaryKey()!.Properties.Select(property => property.Name));

            var foreignKey = Assert.Single(entity.GetForeignKeys());
            Assert.Equal(s_expectedStringOperationIdG0G1, foreignKey.Properties.Select(property => property.Name));
            Assert.Same(owner, foreignKey.PrincipalEntityType);
            Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
            Assert.Contains(
                entity.GetIndexes(),
                index => index.IsUnique
                    && index
                        .Properties
                        .Select(property =>
                            property.Name)
                        .SequenceEqual(["OperationId", "G0", "G1", "Sequence"]));

            Assert.Contains("T|" + table + "|InnoDB", native);
            Assert.Contains("I|" + table + "|0|OperationId,G0,G1,K0,K1", native);
            Assert.Contains("I|" + table + "|0|OperationId,G0,G1,Sequence", native);
            Assert.Contains("F|" + table + "|OperationId,G0,G1|NativeWorkOwner|OperationId,G0,G1|CASCADE", native);
            Assert.Contains("C|" + table + "|K1|varchar(64)|utf8mb4|utf8mb4_bin|NO", native);
        }
    }

    internal static ServiceProvider DesignServices(
        DbContext context
    )
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
        new MySqlDesignTimeServices().ConfigureDesignTimeServices(services);

        return services.BuildServiceProvider();
    }

    private static string[] WorksetShape(
        IModel model,
        bool physicalSnapshot = false
    ) => model
        .GetEntityTypes()
        .Where(entity => entity.Name.StartsWith("Doka.Graph.Workset.", StringComparison.Ordinal))
        .SelectMany(entity => new[]
            {
                entity.Name
                + ":table:"
                + entity.GetTableName()
                + ":view:"
                + entity.GetViewName()
                + ":keyless:"
                + (entity.FindPrimaryKey() is null
                    && !entity
                        .GetKeys()
                        .Any()),
                entity.Name
                + ":pk:"
                + string.Join(
                    ",",
                    entity
                        .FindPrimaryKey()
                        ?.Properties
                        .Select(property => property.Name)
                    ?? []),
            }
            .Concat(
                entity
                    .GetProperties()
                    .Select(property => entity.Name
                        + ":property:"
                        + property.Name
                        + ":"
                        + (physicalSnapshot
                            ? SnapshotPropertyType(property)
                            : property.ClrType)
                        + ":"
                        + property.IsNullable
                        + ":"
                        + property.GetMaxLength()))
            .Concat(
                entity
                    .GetIndexes()
                    .Select(index => entity.Name
                        + ":index:"
                        + index.IsUnique
                        + ":"
                        + string.Join(",", index.Properties.Select(property => property.Name))))
            .Concat(
                entity
                    .GetForeignKeys()
                    .Select(key => entity.Name
                        + ":fk:"
                        + string.Join(",", key.Properties.Select(property => property.Name))
                        + ":"
                        + key.PrincipalEntityType.Name
                        + ":"
                        + string.Join(",", key.PrincipalKey.Properties.Select(property => property.Name)))))
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Type SnapshotPropertyType(
        IProperty property
    )
    {
        var installedResult = GraphWorksetDescriptor.ResultRoles.Any(role => property.DeclaringType.Name.EndsWith(
            ":Result" + role,
            StringComparison.Ordinal));

        var result = property.DeclaringType.Name.EndsWith(":Result", StringComparison.Ordinal) || installedResult;

        if (installedResult
            && property is { IsNullable: false, Name.Length: > 1 }
            && property.Name[0] == 'G'
            && int.TryParse(property.Name.AsSpan(1), out _)
            && Nullable.GetUnderlyingType(property.ClrType) is { } physical)
        {
            Assert.Contains(
                property.GetContainingForeignKeys(),
                foreignKey =>
                    foreignKey.PrincipalEntityType.Name.EndsWith(":Owner", StringComparison.Ordinal)
                    && foreignKey.PrincipalKey.Properties.Any(principal => principal.Name == property.Name));

            // WHY: Required owner-scope columns keep nullable CLR slots only in the runtime result carrier.
            return physical;
        }

        var logical = property.Name switch
        {
            "Kind" => typeof(EdgeKind),
            "EffectKind" => typeof(GraphDirectEdgeChangeKind),
            _ => null,
        };

        if (!result
            || logical is null)
        {
            return property.ClrType;
        }

        Assert.Equal(logical, property.ClrType);
        var converter = property.GetRelationalTypeMapping()
            .Converter;

        var provider = Enum.GetUnderlyingType(logical);
        Assert.NotNull(converter);
        Assert.Equal(typeof(EnumToNumberConverter<,>).MakeGenericType(logical, provider), converter.GetType());

        // WHY: Migration snapshots retain these two numeric storage slots; compiled models retain their enums.
        return provider;
    }

    private static string[] DesignNativeFacts(
        IModel model
    ) => model
        .GetEntityTypes()
        .SelectMany(entity => entity
            .GetAnnotations()
            .Select(annotation => entity.Name
                + ":"
                + annotation.Name
                + ":"
                + FacetValue(annotation.Value))
            .Concat(
                entity
                    .GetProperties()
                    .SelectMany(property => property
                        .GetAnnotations()
                        .Select(annotation =>
                            entity.Name
                            + ":"
                            + property.Name
                            + ":"
                            + annotation.Name
                            + ":"
                            + FacetValue(annotation.Value)))))
        .Where(fact => fact.Contains(":Doka:MySql:", StringComparison.Ordinal)
            || fact.Contains(":Relational:Collation:", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string FacetValue(
        object? value
    ) => value is Array array
        ? string.Join(",", array.Cast<object?>())
        : value?.ToString() ?? "null";

    private static async Task<string[]> ReadNativeSchemaAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var queries = new[]
        {
            "SELECT CONCAT('T|',TABLE_NAME,'|',ENGINE) FROM information_schema.TABLES WHERE TABLE_SCHEMA=@schema",
            """
            SELECT CONCAT('C|',TABLE_NAME,'|',COLUMN_NAME,'|',COLUMN_TYPE,'|',COALESCE(CHARACTER_SET_NAME,
            ''),'|',COALESCE(COLLATION_NAME,''),'|',IS_NULLABLE) FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=@schema
            """,
            """
            SELECT CONCAT('I|',TABLE_NAME,'|',NON_UNIQUE,'|',GROUP_CONCAT(COLUMN_NAME
            ORDER BY SEQ_IN_INDEX)) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=@schema
            GROUP BY TABLE_NAME,INDEX_NAME,NON_UNIQUE
            """,
            """
            SELECT CONCAT('F|',k.TABLE_NAME,'|',GROUP_CONCAT(k.COLUMN_NAME
            ORDER BY k.ORDINAL_POSITION),'|',k.REFERENCED_TABLE_NAME,'|',
            GROUP_CONCAT(k.REFERENCED_COLUMN_NAME ORDER BY k.ORDINAL_POSITION),'|',r.DELETE_RULE)
            FROM information_schema.KEY_COLUMN_USAGE k
            JOIN information_schema.REFERENTIAL_CONSTRAINTS r ON r.CONSTRAINT_SCHEMA=k.CONSTRAINT_SCHEMA AND
            r.TABLE_NAME=k.TABLE_NAME AND r.CONSTRAINT_NAME=k.CONSTRAINT_NAME
            WHERE k.TABLE_SCHEMA=@schema AND k.REFERENCED_TABLE_NAME IS NOT NULL
            GROUP BY k.TABLE_NAME,k.CONSTRAINT_NAME,k.REFERENCED_TABLE_NAME,r.DELETE_RULE
            """,
        };

        var connection = context.Database.GetDbConnection();
        var result = new List<string>();

        foreach (var query in queries)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = query;
            var parameter = command.CreateParameter();
            parameter.ParameterName = "schema";
            parameter.DbType = DbType.String;
            parameter.Value = connection.Database;
            command.Parameters.Add(parameter);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(reader.GetString(0));
            }
        }

        return result
            .Order(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
