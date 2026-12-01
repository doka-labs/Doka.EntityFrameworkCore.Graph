namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    [Fact]
    public async Task ToUtc_CapturedTimeConverter_WorksOrdinaryAndIsExplicitlyRejectedByCompiledProfile()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Time(time => time.UseInputConverter(value =>
                DateTime.SpecifyKind(value - offset, DateTimeKind.Utc))));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(ordinary);
        var local = new DateTime(
            2026,
            1,
            1,
            12,
            0,
            0,
            DateTimeKind.Unspecified);

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.Opaque",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var converted = descriptor.TimePolicy!.ToUtc(local);
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var assembly = result.Load();
        var generatedModel = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedModel
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = fixture.Create(model: model);

        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(compiled.Graph<BasicGraph>);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(
            new DateTime(
                2026,
                1,
                1,
                9,
                0,
                0,
                DateTimeKind.Utc),
            converted);

        Assert.True(descriptor.HasOpaqueTimeConverter);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal("GX-COMPILED-PROFILE", error.DiagnosticCode);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
