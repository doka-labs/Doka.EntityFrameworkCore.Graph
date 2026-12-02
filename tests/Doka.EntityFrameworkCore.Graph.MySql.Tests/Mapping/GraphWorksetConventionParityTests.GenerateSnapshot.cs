namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionParityTests
{
    /// <summary>Checks native snapshot schema for converted host values and private operational properties.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GenerateSnapshot_NativeSnapshot_PreservesConvertedHostSchemaAndPrivateTypesWithoutPhantomDiff(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = GraphWorksetConventionTests.CreateContext(database);
        await GraphWorksetConventionTests.SeedAsync(ordinary, cancellationToken);
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var runtime = ordinary.Model;
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(runtime, typeof(GraphWorksetConventionTests.ConventionGraph));

        // Act
        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot(
                "Doka.Graph.NativeConventions.Generated",
                typeof(GraphWorksetConventionTests.ConventionContext),
                "ConventionSnapshot",
                design);

        var compilation = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["ConventionSnapshot.cs"] = source,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var snapshotType = compilation
            .Load()
            .GetType("Doka.Graph.NativeConventions.Generated.ConventionSnapshot")!;

        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var restored = ordinary
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        await using var repeated = GraphWorksetConventionTests.CreateContext(database);
        var repeatedDesign = repeated.GetService<IDesignTimeModel>()
            .Model;

        var repeatedDifferences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), repeatedDesign.GetRelationalModel());

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Empty(differences);
        Assert.Empty(repeatedDifferences);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            PrivateProviderShape(runtime, descriptor.Workset),
            PrivateProviderShape(restored, descriptor.Workset));

        AssertConventionMappings(runtime, descriptor.Workset);
        AssertConventionMappings(design, descriptor.Workset);
        AssertSnapshotProviderMappings(restored, descriptor.Workset);
        Assert.Equal(
            s_expectedStringConventionEdgesConventionGraphsConventionNodes,
            restored
                .GetEntityTypes()
                .Select(entity => entity.GetTableName())
                .OfType<string>()
                .Order(StringComparer.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
