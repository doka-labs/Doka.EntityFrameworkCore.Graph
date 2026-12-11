namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateSnapshot_ForeignNamespaceWithSameNameTypes_BuildsWithoutModelDifferences(
        bool releaseCandidate
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => Configure(model, "host"));
        await using var services = GraphModelParityTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.Migrations", typeof(MappingContext), "AccessSnapshot", design);

        if (releaseCandidate)
        {
            source = ReleaseCandidateValues(source);
        }

        const string decoys = """
            namespace GraphAcceptance.Migrations;

            internal static class GraphHostProofModelIndexTests
            {
                internal sealed class SelectedGraph;

                internal sealed class UnselectedGraph;
            }

            internal sealed class SelectedGraph;

            internal sealed class UnselectedGraph;
            """;

        // Act
        var result = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Snapshot.cs"] = source,
                ["Decoys.cs"] = decoys,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshot = (ModelSnapshot)Activator.CreateInstance(
            result
                .Load()
                .GetType("GraphAcceptance.Migrations.AccessSnapshot")!,
            nonPublic: true)!;

        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        var tokens = Enumerable
            .Range(0, (int)restored.FindAnnotation(GraphCompiledModelBindings.AccessTypesAnnotationName)!.Value!)
            .Select(index => restored.FindAnnotation(GraphCompiledModelBindings.AccessTypeAnnotationName(index))!.Value)
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(differences);
        Assert.Equal(
            new[] { typeof(SelectedGraph), typeof(UnselectedGraph) }
                .Select(GraphCompiledModelBindings.TypeToken)
                .Order(StringComparer.Ordinal),
            tokens
                .Select(token => releaseCandidate
                    ? GraphCompiledModelBindings.TypeToken(Assert.IsType<Type>(token, exactMatch: false))
                    : Assert.IsType<string>(token))
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            releaseCandidate,
            restored
                .GetAnnotations()
                .Any(annotation => annotation.Value is Type));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task CompileAsync_ReleaseCandidateTypeValues_ReadTheSameIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "host"));
        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.ReleaseCandidateIndex");
        var changed = sources.ToDictionary(pair => pair.Key, pair => ReleaseCandidateValues(pair.Value));

        // Act
        var result = await compiler.CompileAsync(
            changed,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = fixture.Create(model: model);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.NotEqual(
            sources.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            changed.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        Assert.Contains(model.GetAnnotations(), annotation => annotation.Value is Type);
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(
            new[] { typeof(SelectedGraph), typeof(UnselectedGraph) }.OrderBy(
                type => type.FullName,
                StringComparer.Ordinal),
            GraphCompiledModelBindings
                .ReadAccessTypes(model)
                .OrderBy(type => type.FullName, StringComparer.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Writes the access inventory as release candidate 1 generated it: typeof values.</summary>
    private static string ReleaseCandidateValues(
        string code
    ) => new[] { typeof(SelectedGraph), typeof(UnselectedGraph) }.Aggregate(
        code,
        (current, type) => current.Replace(
            Quoted(type),
            "typeof(global::" + type.FullName!.Replace('+', '.') + ")",
            StringComparison.Ordinal));

    private static string Quoted(
        Type type
    ) => "\"" + GraphCompiledModelBindings.TypeToken(type) + "\"";
}
