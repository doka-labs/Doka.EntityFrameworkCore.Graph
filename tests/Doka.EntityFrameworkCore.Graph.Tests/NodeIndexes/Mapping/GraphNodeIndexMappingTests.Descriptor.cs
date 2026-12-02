namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexMappingTests
{
    /// <summary>Preserves coordinates, key decomposition, and membership inputs without allocating tables.</summary>
    [Theory]
    [InlineData(GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexVisibility.Synchronous)]
    public void Descriptor_ProcessIndexes_RetainExplicitQualifiedSourceRoles(
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Process, visibility));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var spatial = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Kd);
        var ordered = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);
        var spatialSource = Assert.Single(spatial.Sources);
        var orderedSource = Assert.Single(ordered.Sources);

        // Assert
        Assert.Equal(2, spatial.Dimensions);
        Assert.Equal(visibility, spatial.Visibility);
        Assert.Equal(typeof(CompositeSortKey), ordered.SortKeyType);
        Assert.Equal(2, orderedSource.SortKey!.Components.Count);
        Assert.All(descriptor.NodeIndexes, index => Assert.Null(index.Tables));
        Assert.Contains(spatialSource.Properties, property => property.Name == nameof(BasicNode.TenantId));
        Assert.Contains(spatialSource.Properties, property => property.Name == nameof(BasicNode.IsActive));
        if (visibility is GraphNodeIndexVisibility.Synchronous)
        {
            Assert.All(
                descriptor.NodeIndexes,
                index =>
                {
                    var owner = Assert.IsType<GraphNodeIndexRevisionOwnerDescriptor>(index.RevisionOwner);
                    Assert.Equal(
                        typeof(Guid),
                        owner
                            .Entity(context.Model)
                            .FindProperty("Revision")!.ClrType);

                    Assert.DoesNotContain(
                        owner
                            .Entity(context.Model)
                            .GetProperties(),
                        property => property.Name == "A0");
                });
        }
        else
        {
            Assert.DoesNotContain(
                context.Model.GetEntityTypes(),
                entity =>
                    entity.FindAnnotation(GraphNodeIndexModelConvention.AnnotationName)
                        ?.Value is true);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Captures typed queryable storage and narrow generation ownership without host-FK cycles.</summary>
    [Fact]
    public void Descriptor_DatabaseIndexes_HaveGenerationOwnedTypedRowsAndRetainedStorageEvidence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Database));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var spatial = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Kd);
        var tables = spatial.Tables!;
        var entities = tables
            .Entities(context.Model)
            .ToArray();

        var header = entities[0];
        var generation = entities[1];
        var rows = entities[2];
        var ordered = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);
        var orderedRows = ordered.Tables!
            .Entities(context.Model)
            .Last();

        // Assert
        Assert.Equal(typeof(int), orderedRows.FindProperty("O0")!.ClrType);
        Assert.Equal(typeof(long), orderedRows.FindProperty("O1")!.ClrType);
        Assert.Contains(
            orderedRows.GetIndexes(),
            index => !index.IsUnique
                && index
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(
                        s_orderedLookup));

        Assert.Equal(typeof(Guid), header.FindProperty("G0")!.ClrType);
        Assert.Equal(typeof(long), rows.FindProperty("K0")!.ClrType);
        Assert.Equal(typeof(double), rows.FindProperty("A0")!.ClrType);
        Assert.Equal(typeof(double), rows.FindProperty("A1")!.ClrType);
        Assert.Equal(typeof(long), rows.FindProperty("NodeRank")!.ClrType);
        Assert.Equal(s_generationOrdinal, rows.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Same(
            generation,
            Assert.Single(rows.GetForeignKeys())
                .PrincipalEntityType);

        Assert.Same(
            header,
            Assert.Single(generation.GetForeignKeys())
                .PrincipalEntityType);

        Assert.Empty(header.GetForeignKeys());
        Assert.NotNull(descriptor.StorageShape);
        Assert.Contains(rows.Name, descriptor.StorageShape.Document, StringComparison.Ordinal);
        Assert.Contains(descriptor.StorageChecks, checks => checks.EntityName == rows.Name);
        Assert.Contains(rows.FindProperty("A0")!, GraphModelFactSelection.SelectedProperties(descriptor));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
