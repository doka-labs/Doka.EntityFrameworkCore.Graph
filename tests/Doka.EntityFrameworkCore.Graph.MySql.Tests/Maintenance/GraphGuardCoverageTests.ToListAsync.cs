namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Generated metadata retains the same real-alias physical identity and protected validation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToListAsync_CompiledModel_PreservesNativeAliasClaimsAndProtectedNodeIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAliasDatabaseAsync(target, cancellationToken);
        await using var ordinary = database.CreateContext();
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.MaintenanceIdentity.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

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

        var singleton = generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("The generated native model has no actual singleton property.");

        var model = singleton.GetValue(null) as IModel
            ?? throw new InvalidOperationException("The generated native model singleton has the wrong type.");

        await using var compiled = database.CreateContext(model: model);
        await compiled.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await compiled.Database.BeginTransactionAsync(cancellationToken);
        var graph = compiled
            .Graph<AliasGraph>()
            .InGraph(7L);

        using var observation = database.Probe.Observe();

        // Act
        var claims = await AliasClaimQuery(compiled)
            .ToListAsync(cancellationToken);

        var exists = await graph.ContainsNodeAsync("first", cancellationToken);
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal([1, 1], Assert.Single(claims));
        Assert.True(exists);
        Assert.True(report.IsValid);
        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
