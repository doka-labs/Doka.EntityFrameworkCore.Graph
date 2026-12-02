namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Preserves native fact selection across unselected coverage variants.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Descriptor_AbsentCoverage_KeepsNativeFactsAndManifestBytes(
        int version
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => ConfigureLegacyProjection(model, version, false));
        using var changed = fixture.Create(model =>
        {
            ConfigureLegacyProjection(model, version, version != 2);
            model.HasGraph<ProjectionGraph>(_ => { });
        });

        // Act
        var first = OfflineModelFixture.Descriptor<ProjectionGraph>(baseline);
        var second = OfflineModelFixture.Descriptor<ProjectionGraph>(changed);
        var firstManifest = (string)baseline.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var secondManifest = (string)changed.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(firstManifest);
        var targetName = changed.Model.FindEntityType(typeof(ProjectionTarget))!.Name;

        // Assert
        Assert.NotSame(baseline.Model, changed.Model);
        Assert.Empty(first.HostReadProofs);
        Assert.Empty(second.HostReadProofs);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(Encoding.UTF8.GetBytes(firstManifest), Encoding.UTF8.GetBytes(secondManifest));
        Assert.Contains(first.NativeFacts!.Properties, property => property.EntityName == targetName);
        Assert.DoesNotContain(first.NativeFacts.Indexes, index => index.EntityName == targetName);
        Assert.DoesNotContain(second.NativeFacts!.Indexes, index => index.EntityName == targetName);
        Assert.Equal(first.NativeFacts.Properties, second.NativeFacts.Properties);

        // WHY: Record equality compares nested ReadOnlyCollection instances by reference.
        // Serializing the actual records compares every scalar flag and complete ordered array structurally.
        Assert.Equal(
            JsonSerializer.Serialize(first.NativeFacts.Indexes),
            JsonSerializer.Serialize(second.NativeFacts.Indexes));

        Assert.Equal(
            version != 2,
            changed.Model.FindEntityType(typeof(ProjectionTarget))!
                .GetIndexes()
                .Any(index => index.Name == "HostProjectionLookup"));

        var saveIndex = GraphModelMapping.GetHostProofIndex(changed.Model);

        if (version == 2)
        {
            // WHY: This legacy byte fixture explicitly maps adjacency. Its writer selection
            // now exists independently of optional Host proofs; serialized facts stay identical.
            Assert.Same(second, Assert.Single(saveIndex.Definitions));
            Assert.NotEmpty(saveIndex.Entities.SelectMany(entity => entity.AdjacencyBindings));
            Assert.All(saveIndex.Entities, entity => Assert.Empty(entity.DomainBindings));
        }
        else
        {
            Assert.Same(GraphHostProofModelIndex.Empty, saveIndex);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
