namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFacetCopyDdlTests
{
    /// <summary>Restored snapshots retain inline character domains without phantom migration changes.</summary>
    [Theory]
    [MemberData(nameof(RestoreCases))]
    public async Task CompileAsync_InlineFacetProvenance_SurvivesGeneratedSnapshotRestore(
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
        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("Doka.Graph.FacetCopies.Generated", context.GetType(), "FacetCopySnapshot", design);

        // Act
        var compilation = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["FacetCopySnapshot.cs"] = source,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var type = compilation
            .Load()
            .GetType("Doka.Graph.FacetCopies.Generated.FacetCopySnapshot")!;

        var snapshot = (ModelSnapshot)Activator.CreateInstance(type, nonPublic: true)!;
        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Equal(GraphManifest.StorageFormat, expected.StorageShape!.Format);
        Assert.Empty(differences);

        // WHY: EF migration snapshots omit HasNoKey; they are migration metadata, while the
        // separately generated UseModel case verifies the actual executable Graph binding.
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(NativeFacetShape(design), NativeFacetShape(restored));
        AssertFacetDeclarations(restored);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
