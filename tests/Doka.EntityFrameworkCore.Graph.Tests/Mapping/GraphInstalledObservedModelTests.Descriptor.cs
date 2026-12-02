namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInstalledObservedModelTests
{
    /// <summary>Rejects genuine generated storage drift before an installed capability can be created.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("codec")]
    [InlineData("source-unique")]
    [InlineData("owner-missing")]
    [InlineData("rows-missing")]
    [InlineData("storage-missing")]
    [InlineData("default")]
    public async Task Descriptor_GeneratedInstalledStorageDrift_IsRejectedBeforeBinding(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, true, "timestamp"));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(ordinary);
        var expected = Installed(definition);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        if (variant is "owner-missing" or "rows-missing")
        {
            var name = variant is "owner-missing"
                ? expected.Owner.Name
                : expected.Rows.Name;

            files = files.ToDictionary(
                file => file.Key,
                file => file.Value.Replace(
                    "\"" + name + "\"",
                    "\"LostInstalledObservedRole\"",
                    StringComparison.Ordinal));
        }

        var compilation = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));
        var runtime = restored.Model;

        if (variant is not ("owner-missing" or "rows-missing"))
        {
            var rows = (RuntimeEntityType)runtime.FindEntityType(expected.Rows.Name)!;
            var canonical = rows.FindProperty(expected.CanonicalIndex!.Properties[0].Name)!;

            switch (variant)
            {
                case "alias":
                    canonical.SetAnnotation(RelationalAnnotationNames.ColumnName, "ForeignAlias");
                    break;
                case "codec":
                    canonical.TypeMapping = canonical
                        .GetRelationalTypeMapping()
                        .WithComposedConverter(
                            new ValueConverter<int, int>(value => value + 1, value => value - 1));

                    break;
                case "source-unique":
                    rows.AddKey(
                        expected
                            .SourceIndex
                            .Properties
                            .Select(field =>
                                rows.FindProperty(field.Name)!)
                            .ToArray());

                    break;
                case "storage-missing":
                    var manifest = JsonNode.Parse(
                        (string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;

                    manifest[1]![0]![17] = null;
                    ((RuntimeModel)runtime).SetAnnotation(GraphManifest.AnnotationName, manifest.ToJsonString());
                    break;
                case "default":
                    var stamp = expected.StoredFields.Single(field => field.GetRelationalTypeMapping()
                            .StoreTypeNameBase
                        == "timestamp");

                    rows.FindProperty(stamp.Name)!.SetAnnotation(
                        RelationalAnnotationNames.DefaultValueSql,
                        "CURRENT_TIMESTAMP(6)");

                    break;
            }
        }

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => OfflineModelFixture.Descriptor<InstalledGraph>(restored));

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
