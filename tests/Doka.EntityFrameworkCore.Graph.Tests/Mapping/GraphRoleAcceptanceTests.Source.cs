namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_CreationProvenance_DistinguishesExplicitDataDefaultsGenerationAndStructuralRoles(
        bool defaultedData
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            if (defaultedData)
            {
                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .HasDefaultValue("host-note");
            }

            model
                .Entity<BasicEdge>()
                .Property<long>("HostDefault")
                .HasDefaultValue(9L);

            model
                .Entity<BasicEdge>()
                .Property<long>("Computed")
                .HasComputedColumnSql("1");

            model
                .Entity<BasicEdge>()
                .Property<long>("RequiredInput")
                .ValueGeneratedNever();

            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(new GraphData<string?>("provenance"), data => data.Value(row => row.Note))));
        });

        // Act
        var source = OfflineModelFixture.Source<BasicEdge>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var provenance = source.CreationProperties.ToDictionary(
            property => property.Property.Name,
            property => property.ValueSource,
            StringComparer.Ordinal);

        // Assert
        Assert.Equal(GraphCreationValueSource.Data, provenance["Note"]);
        Assert.Equal(GraphCreationValueSource.HostDefault, provenance["HostDefault"]);
        Assert.Equal(GraphCreationValueSource.HostDefault, provenance["BinaryPayload"]);
        Assert.Equal(GraphCreationValueSource.Generated, provenance["Computed"]);
        Assert.Equal(GraphCreationValueSource.Generated, provenance["StorageId"]);
        Assert.Equal(GraphCreationValueSource.Required, provenance["RequiredInput"]);
        Assert.All(
            s_namesGraphIdFromIdToId,
            name =>
                Assert.Equal(GraphCreationValueSource.StructuralRole, provenance[name]));

        Assert.True(source.Metadata.FindProperty("Note")!.IsNullable);
        Assert.Equal(
            defaultedData
                ? "host-note"
                : null,
            source.Metadata
                .FindProperty("Note")!
                .GetDefaultValue());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
