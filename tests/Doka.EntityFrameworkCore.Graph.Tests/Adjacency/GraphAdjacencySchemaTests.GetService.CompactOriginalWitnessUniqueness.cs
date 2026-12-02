namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_CompactOriginalWitnessUniqueness_PreservesNullableGroupsAndNonnullableReferenceKeys(
        bool compactNodes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: true));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var adjacency = GraphModelMapping.Get(design, typeof(GraphLiteralKeyComponentTests.LiteralGraph))
            .Adjacency!;

        var map = design.FindEntityType(
            adjacency.Tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.CompactOriginal)
                .EntityName)!;

        var technical = new[] { "S0", "S1", "Generation", "Original" };

        // Assert
        // WHY: Validate each indexed original descriptor against its physical witness and identity columns.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originalIndex = 0; originalIndex < adjacency.Originals.Count; originalIndex++)
        {
            var original = adjacency.Originals[originalIndex];

            var witness = original
                .WitnessTuple
                .Select(property => property.Name)
                .ToArray();

            var identity = s_namesS0S1GenerationSource
                .Concat(witness)
                .ToArray();

            Assert.All(witness, name => Assert.True(map.FindProperty(name)!.IsNullable));
            Assert.Contains(
                map.GetIndexes(),
                index => index.IsUnique
                    && index
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(identity));

            Assert.DoesNotContain(
                map.GetKeys(),
                key =>
                    key.Properties.Any(property => witness.Contains(property.Name)));
        }

        Assert.Contains(
            map.GetKeys(),
            key =>
                key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(technical));

        Assert.All(technical, name => Assert.False(map.FindProperty(name)!.IsNullable));
        Assert.Contains(
            map.GetReferencingForeignKeys(),
            key =>
                key
                    .PrincipalKey
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(technical));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
