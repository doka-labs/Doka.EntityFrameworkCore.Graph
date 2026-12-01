namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Retains a server default independently of Data provenance and optional read-proof coverage.</summary>
    [Theory]
    [InlineData("literal", false, true, true)]
    [InlineData("literal", true, true, true)]
    [InlineData("sql", false, true, true)]
    [InlineData("sql", true, true, true)]
    [InlineData("required", false, false, false)]
    [InlineData("required", true, false, false)]
    [InlineData("nullable", false, false, true)]
    [InlineData("nullable", true, false, true)]
    public void Get_NativeCreationData_KeepsIndependentDefaultAndOmissionFacts(
        string mode,
        bool proofs,
        bool serverDefault,
        bool canOmit
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureCreation(model, mode, proofs));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(CreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(CreationNode));
        var property = source.CreationProperties.Single(item => item.Property.Name == nameof(CreationNode.Text));
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Equal(GraphCreationValueSource.Data, property.ValueSource);
        Assert.Equal(serverDefault, property.NativeCreation.HasServerDefault);
        Assert.False(property.NativeCreation.IsComputed);
        Assert.False(property.NativeCreation.IsServerIdentity);
        Assert.Equal(PropertySaveBehavior.Save, property.NativeCreation.BeforeSaveBehavior);
        Assert.Equal(canOmit, property.CanOmitForNativeInsert);
        Assert.True(property.CanAssignForNativeInsert);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(proofs, descriptor.HostReadProofs.Count > 0);
        Assert.Equal(
            serverDefault || proofs
                ? GraphManifest.StorageFormat
                : null,
            descriptor.StorageShape?.Format);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Distinguishes server identity, client generation and insertion suppression.</summary>
    [Theory]
    [InlineData("identity", "StorageId", false, true, true, true)]
    [InlineData("client-guid", "ClientId", false, false, false, true)]
    [InlineData("hilo", "StorageId", false, false, false, true)]
    [InlineData("custom-on-add", "Auxiliary", false, false, false, true)]
    [InlineData("computed", "Auxiliary", true, false, true, false)]
    [InlineData("ignored", "Auxiliary", false, false, false, false)]
    public void Get_NativeCreationGeneration_UsesActualProducerAndInsertionBehavior(
        string mode,
        string name,
        bool computed,
        bool identity,
        bool canOmit,
        bool canAssign
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureCreation(model, mode));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(CreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(CreationNode));
        var property = source.CreationProperties.Single(item => item.Property.Name == name);
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.False(property.NativeCreation.HasServerDefault);
        Assert.Equal(computed, property.NativeCreation.IsComputed);
        Assert.Equal(identity, property.NativeCreation.IsServerIdentity);
        Assert.Equal(canOmit, property.CanOmitForNativeInsert);
        Assert.Equal(canAssign, property.CanAssignForNativeInsert);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(GraphManifest.StorageFormat, descriptor.StorageShape!.Format);
        Assert.Empty(descriptor.HostReadProofs);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
