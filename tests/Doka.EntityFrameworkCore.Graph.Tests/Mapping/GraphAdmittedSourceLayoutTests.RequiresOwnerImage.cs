namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdmittedSourceLayoutTests
{
    /// <summary>Malformed owner cycles fail in the shared resolver before an admitted purpose exists.</summary>
    [Fact]
    public void RequiresOwnerImage_CyclicOwnerMetadata_CannotSelectAnImageOrCreateAPurpose()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete: false));
        var original = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var source = original.Sources.Single(value => value.Kind is GraphSourceKind.Recurrence);
        var cycle = new GraphSourceDescriptor(
            source.Path,
            source.Metadata,
            source.Kind,
            source.GraphOwned,
            source.Path,
            source.GraphKey,
            source.Key,
            source.SourceKey,
            source.TargetKey,
            source.EdgeKind,
            source.Order,
            source.Roles,
            source.PrivateProofs,
            source.CreationProperties);

        var malformed = new GraphModelDescriptor(
            original.AccessType,
            original.Identity,
            original.Rules,
            original.GraphKeyType,
            original.NodeKeyType,
            original.EdgeKeyType,
            original.FixedInstanceKey,
            original
                .Sources
                .Select(value => ReferenceEquals(value, source)
                    ? cycle
                    : value)
                .ToArray(),
            original.PrivateInstanceProofs,
            original.NativeFacts,
            original.TimePolicy,
            original.TimeConverter,
            original.HasOpaqueTimeConverter,
            original.IntegrityObligations,
            original.Adjacency,
            original.HostReadProofs,
            original.StorageShape,
            original.StorageChecks);

        // Act
        var failure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(malformed, cycle));

        // Assert
        Assert.Contains(
            "cycle",
            Assert.IsType<GraphMappingException>(failure)
                .Message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>An empty declared scope cannot borrow a same-typed source from another definition.</summary>
    [Fact]
    public void RequiresOwnerImage_EmptyBoundScope_RefusesAForeignActualSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder, false, complete: false);
        var actual = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        var source = actual.Sources.Single(value => value.Kind is GraphSourceKind.Recurrence);
        var empty = new GraphBoundDefinition(
            actual.Declaration,
            actual.GraphKeyType,
            actual.NodeKeyType,
            actual.EdgeKeyType,
            [],
            actual.PrivateInstanceProofs);

        // Act
        var failure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(empty, source));

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
