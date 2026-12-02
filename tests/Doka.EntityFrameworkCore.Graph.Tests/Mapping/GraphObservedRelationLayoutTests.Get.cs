namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>The existing compiled-model Address validator checks newly promoted fields too.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("missing")]
    public async Task Get_GeneratedIncomingPrincipalFieldDrift_IsRejectedBeforeBinding(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(ConfigureLookup);
        var expected = OfflineModelFixture.Descriptor<LookupGraph>(ordinary);
        var principal = expected.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var field = GraphWorksetDescriptor
            .AddressFields(expected, principal)
            .Single(item => item.Origin.Name == nameof(LookupNode.AltA));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        var changedFiles = 0;

        if (variant is "missing")
        {
            var entityName = expected.Workset.AddressEntityName(principal.Metadata.Name);
            files = files.ToDictionary(
                file => file.Key,
                file =>
                {
                    if (!file.Value.Contains("\"" + entityName + "\"", StringComparison.Ordinal)
                        || !file.Value.Contains("\"" + field.Carrier.Name + "\"", StringComparison.Ordinal))
                    {
                        return file.Value;
                    }

                    changedFiles++;

                    return file.Value.Replace(
                        "\"" + field.Carrier.Name + "\"",
                        "\"MissingIncomingField\"",
                        StringComparison.Ordinal);
                });
        }

        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var runtime = restored.Model;

        if (variant is "alias")
        {
            var carrier = runtime.FindEntityType(expected.Workset.AddressEntityName(principal.Metadata.Name))!;
            ((RuntimeProperty)carrier.FindProperty(field.Carrier.Name)!).AddAnnotation(
                "Relational:ColumnName",
                "ForeignAlias");
        }

        // Act
        var failure = Record.Exception(() => GraphModelMapping.Get(runtime, typeof(LookupGraph)));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            variant is "missing"
                ? 1
                : 0,
            changedFiles);

        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("address carrier", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
