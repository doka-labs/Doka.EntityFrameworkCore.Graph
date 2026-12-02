namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofIndexTests
{
    /// <summary>Generated models preserve the installed dependency index and its native provider facts.</summary>
    [Fact]
    public async Task CompileAsync_ActualGeneratedModel_PreservesTheNewDependencyAccessPath()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "missing"));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.HostReadIndexes",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var files = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var modelType = result
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)modelType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var restored = fixture.Create(model: model);
        var actual = restored.Model.FindEntityType(typeof(Rule))!
            .GetIndexes()
            .ToArray();

        var proof = GraphModelMapping
            .GetHostProofIndex(restored.Model)
            .Definitions[0]
            .HostReadProofs[0];

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        var registration = Assert.Single(actual);
        Assert.Equal(
            [nameof(Rule.ScopeId)],
            registration
                .Properties
                .Select(property => property.Name));

        Assert.False(registration.IsUnique);
        Assert.Equal(
            nameof(Rule.ScopeId),
            proof
                .Dependencies[0]
                .DomainKey
                .Properties[0].Name);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
