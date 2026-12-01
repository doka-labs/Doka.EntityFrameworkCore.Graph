namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Cold capture and real generated publication retain the same implicit mapped presence inputs.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task CompileAsync_GeneratedModels_PreserveActualOptionalPresenceFacts(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken, filters: false);
        await using var ordinary = database.CreateContext();
        var descriptor = GraphModelMapping.Get(ordinary.Model, typeof(SharedGraph));
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var expected = GraphModelFactSelection
            .ImplicitPresenceProperties(source.Metadata)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.SharedReadBasis.Generated",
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

        // Act
        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        Assert.True(compilation.ExitCode == 0, compilation.Output);
        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = database.CreateContext(model: model);
        var restored = GraphModelMapping.Get(compiled.Model, typeof(SharedGraph));
        var restoredSource = restored.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        MySqlGraphWriterSourceQuery.ValidateShape(restoredSource);
        await using var transaction = await compiled.Database.BeginTransactionAsync(cancellationToken);
        await compiled
            .Graph<SharedGraph>()
            .InGraph(7L)
            .RebuildAsync(cancellationToken);

        var report = await compiled
            .Graph<SharedGraph>()
            .InGraph(7L)
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            GraphModelFactSelection
                .ImplicitPresenceProperties(restoredSource.Metadata)
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(
            expected,
            name => Assert.Contains(
                restored.NativeFacts!.Properties,
                fact => fact.EntityName == restoredSource.Metadata.Name && fact.PropertyName == name));

        Assert.Equal(!required, expected.Contains(nameof(Detail.PresenceMarker)));
        Assert.True(report.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
