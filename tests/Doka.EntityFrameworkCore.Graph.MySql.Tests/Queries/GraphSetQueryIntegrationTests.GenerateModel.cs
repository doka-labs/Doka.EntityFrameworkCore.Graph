namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task GenerateModel_CompiledInstalledModel_ReconstructsRealResultRolesAndExecutesNativeSets(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("CompiledSet"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var ordinary = database.CreateContext();
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.NativeSet.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        // Act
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

        var model = (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var restored = database.CreateContext(model: model);
        await using var transaction = await restored.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = restored
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1)
            .OrderBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var nodes = await scope.Nodes.LongCountAsync(cancellationToken);
        var layout = scope.Binding.Descriptor.Workset;
        var owners = await restored
            .Set<Dictionary<string, object>>(layout.OwnerEntityName)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Same(model, restored.Model);
        Assert.Equal(
            ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
            model.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(new long[] { 2, 3, 4, 5 }, pairs.Select(pair => pair.Target.Key));
        Assert.Equal(6, nodes);
        Assert.Equal(0, owners);
        Assert.Equal(3, layout.InstalledResultEntities.Count());
        Assert.Equal(
            typeof(int),
            layout
                .RequireResult(scope.Binding.Descriptor)
                .FindProperty("Direct")!.ClrType);

        Assert.All(
            layout.InstalledResultEntities,
            role => Assert.Equal(
                typeof(int),
                role.FindProperty("Direct")!.ClrType));

        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, pairs.Select(pair => pair.IsDirect));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
