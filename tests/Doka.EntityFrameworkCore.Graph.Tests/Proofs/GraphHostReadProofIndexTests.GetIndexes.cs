namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofIndexTests
{
    /// <summary>Uses one domain path when two independent definitions declare the same writer projection.</summary>
    [Fact]
    public void GetIndexes_SharedDependencyRequirements_DoNotDuplicateTheSameNativeIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "shared"));

        // Act
        var indexes = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!
            .GetIndexes()
            .ToArray();

        var definitions = GraphModelMapping.GetHostProofIndex(context.Model)
            .Definitions;

        // Assert
        Assert.Equal(2, definitions.Count);
        var index = Assert.Single(indexes);
        Assert.False(index.IsUnique);
        Assert.Equal(
            [nameof(Rule.ScopeId)],
            index
                .Properties
                .Select(property => property.Name));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
