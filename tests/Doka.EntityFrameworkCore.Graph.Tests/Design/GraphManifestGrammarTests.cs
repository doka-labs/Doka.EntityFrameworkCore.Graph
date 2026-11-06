using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Rejects superseded pre-release encodings without retaining parallel decoding rules.</summary>
public sealed class GraphManifestGrammarTests
{
    /// <summary>Rejects every previous manifest version even when its empty payload would otherwise be valid.</summary>
    /// <param name="version">The obsolete or unknown manifest version.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void PreviousManifestVersionsCannotPublishAccessInventory(
        int version
    )
    {
        // Arrange
        var builder = new ModelBuilder();
        builder.HasAnnotation(
            GraphManifest.AnnotationName,
            "["
            + version.ToString(CultureInfo.InvariantCulture)
            + ",[]]");

        builder.HasAnnotation(GraphCompiledModelBindings.AccessTypesAnnotationName, 0);
        var model = builder.FinalizeModel();

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.ReadAccessTypes(model));

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("version", rejected.Message, StringComparison.Ordinal);
    }

    /// <summary>Accepts the current empty inventory without inventing a graph or optional storage.</summary>
    [Fact]
    public void CurrentEmptyManifestHasNoGraphAccesses()
    {
        // Arrange
        var builder = new ModelBuilder();
        builder.HasAnnotation(
            GraphManifest.AnnotationName,
            "["
            + GraphManifest.Version.ToString(CultureInfo.InvariantCulture)
            + ",[]]");

        builder.HasAnnotation(GraphCompiledModelBindings.AccessTypesAnnotationName, 0);
        var model = builder.FinalizeModel();

        // Act
        var accesses = GraphCompiledModelBindings.ReadAccessTypes(model);

        // Assert
        Assert.Empty(accesses);
    }

    /// <summary>Rejects an obsolete storage document even when its own digest is internally consistent.</summary>
    /// <param name="format">The obsolete native storage format.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PreviousStorageFormatsCannotAuthorizeCurrentNativeLayout(
        int format
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
            GraphHostReadProofMappingTests.ConfigureCreation(model, "literal"));

        var original = OfflineModelFixture.Descriptor<GraphHostReadProofMappingTests.CreationGraph>(context);
        var document = JsonNode.Parse(original.StorageShape!.Document)!;
        document[0] = format;
        var text = document.ToJsonString();
        var shape = new GraphStorageShape(
            format,
            text,
            Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(text))));

        var changed = new GraphModelDescriptor(
            original.AccessType,
            original.Identity,
            original.Rules,
            original.GraphKeyType,
            original.NodeKeyType,
            original.EdgeKeyType,
            original.FixedInstanceKey,
            original.Sources,
            original.PrivateInstanceProofs,
            original.NativeFacts,
            original.TimePolicy,
            original.TimeConverter,
            original.HasOpaqueTimeConverter,
            original.IntegrityObligations,
            original.Adjacency,
            original.HostReadProofs,
            shape,
            original.StorageChecks);

        // Act
        var failure = Record.Exception(() => GraphManifestCodeGenerator.ValidateStorageShape(changed));

        // Assert
        Assert.Equal(shape, changed.StorageShape);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
