namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    /// <summary>Rejects malformed or changed creation permission records before generated model publication.</summary>
    [Theory]
    [InlineData("missing-facts")]
    [InlineData("null-facts")]
    [InlineData("extra-creation-field")]
    [InlineData("extra-fact")]
    [InlineData("missing-fact")]
    [InlineData("illegal-boolean")]
    [InlineData("illegal-save-behavior")]
    [InlineData("changed-server-default")]
    [InlineData("changed-computed")]
    [InlineData("changed-server-identity")]
    [InlineData("changed-save-behavior")]
    [InlineData("missing-destination")]
    [InlineData("duplicate-destination")]
    [InlineData("missing-shape")]
    [InlineData("legacy-shape-format")]
    public async Task CompileAsync_TamperedGeneratedNativeCreation_IsRejectedBeforeTypedAccess(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary =
            fixture.Create(model => GraphHostReadProofMappingTests.ConfigureCreation(model, "literal"));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var definition = root[1]![0]!;
        var source = definition[12]!
            .AsArray()
            .Single(item => item![1]!.GetValue<string>()
                == ordinary.Model.FindEntityType(typeof(GraphHostReadProofMappingTests.CreationNode))!.Name)!;

        var creation = source[13]!.AsArray();
        var item = creation.Single(record => record![0]![1]!.GetValue<string>()
            == nameof(GraphHostReadProofMappingTests.CreationNode.Text))!;

        TamperNativeCreation(variant, definition, creation, item);

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var changedLiteral = helper.Literal(root.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(originalLiteral, changedLiteral, StringComparison.Ordinal));

        // Act
        var result = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var invalid = fixture.Create(model: ReadModel(result.Load()));
        var failure = Record.Exception(() => GraphModelMapping.Get(

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            invalid.Model,
            typeof(GraphHostReadProofMappingTests.CreationGraph)));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void TamperNativeCreation(
        string variant,
        JsonNode definition,
        JsonArray creation,
        JsonNode item
    )
    {
        switch (variant)
        {
            case "missing-facts":
                item
                    .AsArray()
                    .RemoveAt(2);

                break;
            case "null-facts":
                item[2] = null;
                break;
            case "extra-creation-field":
                item
                    .AsArray()
                    .Add(false);

                break;
            case "extra-fact":
                item[2]!
                    .AsArray()
                    .Add(false);

                break;
            case "missing-fact":
                item[2]!
                    .AsArray()
                    .RemoveAt(3);

                break;
            case "illegal-boolean":
                item[2]![0] = "true";
                break;
            case "illegal-save-behavior":
                item[2]![3] = 999;
                break;
            case "changed-server-default":
                item[2]![0] = false;
                break;
            case "changed-computed":
                item[2]![1] = true;
                break;
            case "changed-server-identity":
                item[2]![2] = true;
                break;
            case "changed-save-behavior":
                item[2]![3] = (int)PropertySaveBehavior.Throw;
                break;
            case "missing-destination":
                creation.Remove(item);
                break;
            case "duplicate-destination":
                creation.Add(item.DeepClone());
                break;
            case "missing-shape":
                definition[17] = null;
                break;
            case "legacy-shape-format":
                definition[17]![0] = 1;
                break;
        }
    }

    /// <summary>Selects creation transport across definitions without coupling it to read-proof selection.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompileAsync_One_DefaultBearingDefinitionSelectsV5WithoutLosingTheIndependentTrivialDefinition(
        bool proofs
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphHostReadProofMappingTests.ConfigureCreation(
            model,
            "literal",
            proofs,
            mixed: true));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var generated = GraphModelMapping.Get(restored.Model, typeof(GraphHostReadProofMappingTests.CreationGraph));
        var trivial = GraphModelMapping.Get(restored.Model, typeof(GraphHostReadProofMappingTests.OtherCreationGraph));
        var index = GraphModelMapping.GetHostProofIndex(restored.Model);
        var manifest = (string)restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            2,
            document
                .RootElement[1]
                .GetArrayLength());

        Assert.Equal(GraphManifest.StorageFormat, generated.StorageShape!.Format);
        Assert.Null(trivial.StorageShape);
        Assert.All(
            trivial.Sources.SelectMany(source => source.CreationProperties),
            property => Assert.NotNull(property.NativeCreation));

        Assert.Equal(
            proofs
                ? 1
                : 0,
            index.Definitions.Count);

        Assert.Equal(proofs, generated.HostReadProofs.Count > 0);
        Assert.Empty(trivial.HostReadProofs);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects selected codec drift in a real generated model with unchanged native representation.</summary>
    [Fact]
    public async Task CompileAsync_ChangedSelectedConverterInAnActualGeneratedModel_CannotMatchTheCompleteStorageShape()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge.HasData(
                new GraphData<EdgeKind>("kind-data"),
                data => data.Value(row => row.Kind))));
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var shift = new ValueConverter<EdgeKind, EdgeKind>(
            value => (EdgeKind)((byte)value + 1),
            value => (EdgeKind)((byte)value - 1));

        // Act
        var baselineResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var changedResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadModel(baselineResult.Load()));
        await using var changed = fixture.Create(model: ReadModel(changedResult.Load()));

        // WHY: EF binds runtime model dependencies before its selected type mappings are read;
        // mutate the initialized model before Graph creates or caches any typed binding.
        var changedModel = changed.Model;
        var property =
            (RuntimeProperty)changedModel.FindEntityType(typeof(BasicEdge))!.FindProperty(nameof(BasicEdge.Kind))!;

        var originalMapping = property.GetRelationalTypeMapping();
        property.TypeMapping = originalMapping.WithComposedConverter(shift);
        var changedMapping = property.GetRelationalTypeMapping();
        var originalConverter = originalMapping.Converter!;
        var changedConverter = changedMapping.Converter!;

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var baselineFailure = Record.Exception(() => GraphModelMapping.Get(baseline.Model, typeof(BasicGraph)));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var changedFailure = Record.Exception(() => GraphModelMapping.Get(changed.Model, typeof(BasicGraph)));
        var before = (byte)originalConverter.ConvertToProvider(EdgeKind.Directed)!;
        var after = (byte)changedConverter.ConvertToProvider(EdgeKind.Directed)!;

        // Assert
        Assert.True(baselineResult.ExitCode == 0, baselineResult.Output);
        Assert.True(changedResult.ExitCode == 0, changedResult.Output);
        Assert.Null(baselineFailure);
        Assert.Equal(originalMapping.StoreType, changedMapping.StoreType);
        Assert.Equal(originalConverter.ProviderClrType, changedConverter.ProviderClrType);
        Assert.Equal((byte)0, before);
        Assert.Equal((byte)1, after);
        var mappingFailure = Assert.IsType<GraphMappingException>(changedFailure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, mappingFailure.Reason);
        Assert.Contains("mapping or converter", mappingFailure.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
