namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>Generated binding reuses exact incoming tuples, facets, sentinels and query-only carriers.</summary>
    [Theory]
    [InlineData("lookup")]
    [InlineData("shared")]
    public async Task CompileAsync_GeneratedObservedLayout_PreservesOrdinaryMetadataAndAvoidsMigrationStorage(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, mode));
        var access = mode is "lookup"
            ? typeof(LookupGraph)
            : typeof(SharedGraph);

        var expected = GraphModelMapping.Get(ordinary.Model, access);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, access);
        var dependent = actual.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var before = expected.Sources.Single(source => source.Path == dependent.Path);
        var layout = GraphWorksetDescriptor.ObservedLayout(actual, dependent, dependent.SourceKey!);
        var previous = GraphWorksetDescriptor.ObservedLayout(expected, before, before.SourceKey!);
        var migration = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(
                null,
                ordinary
                    .GetService<IDesignTimeModel>()
                    .Model
                    .GetRelationalModel());

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            ordinary.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.Equal(previous.Fields.Select(FieldShape), layout.Fields.Select(FieldShape));
        Assert.Equal(previous.PrimaryKey, layout.PrimaryKey);
        Assert.Equal(previous.PrincipalKey, layout.PrincipalKey);
        Assert.Equal(previous.CanonicalKey, layout.CanonicalKey);
        Assert.DoesNotContain(
            migration.OfType<CreateTableOperation>(),
            operation => operation.Name.StartsWith("Doka.Graph.Workset", StringComparison.Ordinal));

        Assert.All(
            layout.Fields,
            field =>
            {
                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetTableName());
                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetViewName());
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
