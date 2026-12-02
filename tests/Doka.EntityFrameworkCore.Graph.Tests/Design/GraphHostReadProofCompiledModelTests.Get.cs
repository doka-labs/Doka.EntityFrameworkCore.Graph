namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    /// <summary>Rejects actual generated metadata drift before its first typed Graph binding.</summary>
    [Theory]
    [InlineData("codec")]
    [InlineData("alias")]
    [InlineData("missing")]
    [InlineData("lift")]
    public async Task Get_GeneratedAddressMetadata_RejectsExactOriginAliasCodecAndLiftDrift(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var optional = variant is "lift";
        await using var ordinary = fixture.Create(model => ConfigureAddressModel(
            model,
            optional
                ? "optional"
                : "scalar"));

        var access = AddressAccess(
            optional
                ? "optional"
                : "scalar");

        var expected = GraphModelMapping.Get(ordinary.Model, access);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        if (variant is "missing" or "lift")
        {
            var before = variant is "missing"
                ? "\"P0\""
                : "typeof(int?)";

            var after = variant is "missing"
                ? "\"MissingP0\""
                : "typeof(long?)";

            files = files.ToDictionary(
                file => file.Key,
                file => file.Value.Replace(before, after, StringComparison.Ordinal));
        }

        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var runtime = restored.Model;

        if (variant is "codec" or "alias")
        {
            var source = expected.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
            var carrier = runtime.FindEntityType(expected.Workset.AddressEntityName(source.Metadata.Name))!;

            if (variant is "codec")
            {
                var property = (RuntimeProperty)carrier.FindProperty("L0")!;
                property.TypeMapping = property
                    .GetRelationalTypeMapping()
                    .WithComposedConverter(
                        new ValueConverter<long, long>(value => value + 1, value => value - 1));
            }
            else
            {
                ((RuntimeProperty)carrier.FindProperty("P0")!).AddAnnotation("Relational:ColumnName", "P2");
            }
        }

        // Act
        var failure = Record.Exception(() => GraphModelMapping.Get(runtime, access));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("address carrier", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
