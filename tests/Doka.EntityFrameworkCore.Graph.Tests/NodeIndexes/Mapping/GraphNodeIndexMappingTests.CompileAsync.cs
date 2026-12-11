namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexMappingTests
{
    /// <summary>Preserves actual sort-key type authority and native storage through real generated C# models.</summary>
    [Theory]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Synchronous)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Synchronous)]
    public async Task CompileAsync_GeneratedModels_RetainIndexContractsAndCompositeSortKeys(
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, storage, visibility));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = OfflineModelFixture.Descriptor<BasicGraph>(ordinary);
        var files = Generate(ordinary, services);

        // Act
        var compilation = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));
        var actual = OfflineModelFixture.Descriptor<BasicGraph>(restored);
        var ordered = Assert.Single(actual.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.Equal(expected.NodeIndexes.Select(index => index.Name), actual.NodeIndexes.Select(index => index.Name));
        Assert.Equal(typeof(CompositeSortKey), ordered.SortKeyType);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.All(
            ordered.Sources[0].SortKey!.Properties,
            property =>
                Assert.Same(restored.Model, property.Metadata.DeclaringType.Model));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Round-trips migration snapshots with private index schema and known key types.</summary>
    [Theory]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Synchronous)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Synchronous)]
    public async Task CompileAsync_MigrationSnapshots_RetainIndexSchemaAndManifest(
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => Configure(model, storage, visibility));
        await using var services = GraphModelParityTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.NodeIndexes", typeof(MappingContext), "IndexSnapshot", design);

        // Act
        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshot = (ModelSnapshot)Activator.CreateInstance(
            result
                .Load()
                .GetType("GraphAcceptance.NodeIndexes.IndexSnapshot")!,
            nonPublic: true)!;

        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        var keyTypes = restored
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(
                GraphNodeIndexModelAnnotations.TypePrefix,
                StringComparison.Ordinal))
            .Select(annotation => annotation.Value)
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(differences);
        Assert.Equal(GraphCompiledModelBindings.TypeToken(typeof(CompositeSortKey)), Assert.Single(keyTypes));
        Assert.Equal(
            design.FindAnnotation(GraphNodeIndexModelAnnotations.InventoryName(0))!.Value,
            restored.FindAnnotation(GraphNodeIndexModelAnnotations.InventoryName(0))!.Value);

        Assert.Equal(
            design.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects removal of the complete index record even when ordinary graph metadata remains valid.</summary>
    [Fact]
    public async Task CompileAsync_DroppedGeneratedIndexInventory_FailsClosed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Process));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var document = JsonNode.Parse(manifest)!;
        document[1]![0]!
            .AsArray()
            .RemoveAt(18);

        var helper = services.GetRequiredService<ICSharpHelper>();
        var before = helper.Literal(manifest);
        var after = helper.Literal(document.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(before, after, StringComparison.Ordinal));

        // Act
        var compilation = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));

        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(restored.Graph<BasicGraph>);

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        var error = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, error.Reason);
        Assert.Contains("lost its complete index records", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reads sort-key Type values generated by release candidate 1 and rejects a foreign key token.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompileAsync_ChangedSortKeyAnnotation_ReadsTypeValuesAndRejectsForeignTokens(
        bool releaseCandidate
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
            Configure(model, GraphNodeIndexStorage.Process));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var token = "\"" + GraphCompiledModelBindings.TypeToken(typeof(CompositeSortKey)) + "\"";
        var replacement = releaseCandidate
            ? "typeof(global::" + typeof(CompositeSortKey).FullName!.Replace('+', '.') + ")"
            : "\"" + GraphCompiledModelBindings.TypeToken(typeof(GraphTypeTokenTests)) + "\"";

        var sources = Generate(ordinary, services);
        var changed = sources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(token, replacement, StringComparison.Ordinal));

        // Act
        var compilation = await compiler.CompileAsync(
            changed,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => OfflineModelFixture.Descriptor<BasicGraph>(restored));

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.NotEqual(
            sources.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            changed.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        if (releaseCandidate)
        {
            Assert.Null(failure);
            Assert.Equal(
                typeof(CompositeSortKey),
                Assert.Single(
                        OfflineModelFixture
                            .Descriptor<BasicGraph>(restored)
                            .NodeIndexes,
                        index => index.Kind is GraphNodeIndexKind.Ordered)
                    .SortKeyType);
        }
        else
        {
            Assert.Equal(
                GraphMappingFailureReason.InvalidManifest,
                Assert.IsType<GraphMappingException>(failure)
                    .Reason);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
