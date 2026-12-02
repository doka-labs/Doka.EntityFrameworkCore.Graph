namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    [Fact]
    public void Descriptor_OmittedAdjacency_RetainsCurrentManifestAndNoPersistentDerivedTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            // WHY: Removing generated identities keeps this profile free of optional retained storage.
            model
                .Entity<BasicNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<BasicEdge>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        using var manifest = JsonDocument.Parse(
            (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!);

        var tagged = context
            .Model
            .GetEntityTypes()
            .Where(entity =>
                entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is not null)
            .ToArray();

        // Assert
        Assert.Null(descriptor.Adjacency);
        Assert.Null(descriptor.StorageShape);
        Assert.Empty(tagged);
        Assert.Equal(
            GraphManifest.Version,
            manifest
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            18,
            manifest
                .RootElement[1][0]
                .GetArrayLength());
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("retain")]
    [InlineData("repeat")]
    public void Descriptor_CallbackPublication_IsAtomicAndRetainedBuilderCannotChangeTheSelection(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? callbackError = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                GraphAdjacencyBuilder? retained = null;
                graph.Adjacency(storage =>
                {
                    storage.ToTables("AtomicAdj");
                    retained = storage;
                });

                if (variant == "throw")
                {
                    callbackError = Record.Exception(() => graph.Adjacency(storage =>
                    {
                        storage.CompactNodeReferences();
                        throw new InvalidOperationException("callback failed");
                    }));
                }
                else if (variant == "retain")
                {
                    retained!.CompactOriginalReferences();
                }
                else
                {
                    graph.Adjacency(storage => storage.ToTables("AtomicAdj"));
                }
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var selected = descriptor.Adjacency!.Declaration;

        // Assert
        Assert.Equal("AtomicAdj", selected.TablePrefix);
        Assert.False(selected.CompactNodes);
        Assert.False(selected.CompactOriginals);
        Assert.Equal(variant == "throw", callbackError is InvalidOperationException);
    }
}
