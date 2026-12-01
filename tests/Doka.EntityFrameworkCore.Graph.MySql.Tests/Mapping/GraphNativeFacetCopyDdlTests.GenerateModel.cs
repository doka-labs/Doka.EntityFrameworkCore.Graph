namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFacetCopyDdlTests
{
    /// <summary>Compiled runtime bindings retain the same finite native facts and validate copied addresses.</summary>
    [Theory]
    [MemberData(nameof(RestoreCases))]
    public async Task GenerateModel_InlineFacetProvenance_SurvivesCompiledModelRestore(
        string target,
        string profile
    )
    {
        // Arrange
        await using var context = Create<WithGraph>(target, profile);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var expected = GraphModelMapping.Get(design, typeof(FacetGraph<string>));
        await using var services = GraphWorksetModelTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = context.GetType(),
            ModelNamespace = "Doka.Graph.FacetCopies.Compiled",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var sources = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            sources.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var type = compilation
            .Load()
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var restored = (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = Create<WithGraph>(target, profile, restored);
        var actual = GraphModelMapping.Get(compiled.Model, typeof(FacetGraph<string>));
        actual.Workset.ValidateAddresses(actual);

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Equal(GraphManifest.StorageFormat, expected.StorageShape!.Format);
        Assert.Same(restored, compiled.Model);
        Assert.Equal(expected.NativeFacts!.Properties, actual.NativeFacts!.Properties);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
