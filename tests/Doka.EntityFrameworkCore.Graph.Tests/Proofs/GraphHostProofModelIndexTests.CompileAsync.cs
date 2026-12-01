namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData("branches")]
    [InlineData("allmapped")]
    [InlineData("correlated")]
    [InlineData("mixed")]
    public async Task CompileAsync_GeneratedModels_PreserveTheCompleteSelectedInstanceFamily(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => ConfigureFamilyVariant(model, variant, false));
        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        var expectedManifest = GraphManifestCodeGenerator.Generate(expected.Definitions);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.InstanceFamily");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var compiled = ReadModel(result.Load());
        await using var context = fixture.Create(model: compiled);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);
        var manifest = GraphManifestCodeGenerator.Generate(actual.Definitions);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Same(compiled, context.Model);
        Assert.Equal(expectedManifest, manifest);
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a')", "enum('A')", "enum('a')")]
    [InlineData("set('a','b')", "set('b','a')", "set('a','b')")]
    public async Task CompileAsync_GeneratedModels_KeepTheActualFiniteFamilyVarcharAndNativeDomain(
        string first,
        string second,
        string canonical
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            canonical,
            false));

        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        var expectedManifest = GraphManifestCodeGenerator.Generate(expected.Definitions);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.FiniteFamily");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = fixture.Create(model: model);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);
        var proof = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RepresentationProofs");

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expectedManifest, GraphManifestCodeGenerator.Generate(actual.Definitions));
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(
            first.StartsWith("set", StringComparison.Ordinal)
                ? "varchar(3)"
                : "varchar(1)",
            proof.FindProperty("GraphAddress1")!.GetColumnType());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("host")]
    [InlineData("private")]
    public async Task CompileAsync_ActualGenerated_UseModelDiscoversTheSameIndexBeforeAnyTypedGraph(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, mode));
        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.ProofIndex");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = fixture.Create(model: model);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Same(model, context.Model);
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(expected.IsEmpty, actual.IsEmpty);
        Assert.All(actual.Entities, entity => Assert.Same(model, entity.Metadata.Model));
        Assert.Contains(
            sources.Values,
            code => code.Contains(
                GraphCompiledModelBindings.AccessTypesAnnotationName,
                StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
