namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetModelTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        var options = CompiledModelOptions();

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

        var compiledModel =
            (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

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
            "Snapshot compiler exit=" + snapshotResult.ExitCode + "; compiled model exit=" + compilation.ExitCode);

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
        AssertWorksetHelpers(runtime, design, nativeFacts, installed);
    }

    private static CompiledModelCodeGenerationOptions CompiledModelOptions()
    {
        return new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.NativeAcceptance.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };
    }

    private static void AssertWorksetHelpers(
        IModel runtime,
        IModel design,
        string[] nativeFacts,
        bool installed
    )
    {
        var helpers = runtime
            .GetEntityTypes()
            .Where(entity => entity.Name.StartsWith("Doka.Graph.Workset.", StringComparison.Ordinal))
            .ToArray();

        var header = Assert.Single(helpers, entity => entity.Name.EndsWith(":Header", StringComparison.Ordinal));
        AssertUnstoredHelper(header, s_expectedStringEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExist);
        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), property.ClrType));
        var node = Assert.Single(helpers, entity => entity.Name.EndsWith(":Node", StringComparison.Ordinal));
        AssertUnstoredHelper(node, s_expectedStringG0G1K0K1OperationIdSequence);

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

    private static void AssertUnstoredHelper(
        IEntityType helper,
        string[] expectedProperties
    )
    {
        Assert.Null(helper.FindPrimaryKey());
        Assert.Empty(helper.GetKeys());
        Assert.Null(helper.GetTableName());
        Assert.Null(helper.GetViewName());
        Assert.Equal(
            expectedProperties,
            helper
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));
    }
}
