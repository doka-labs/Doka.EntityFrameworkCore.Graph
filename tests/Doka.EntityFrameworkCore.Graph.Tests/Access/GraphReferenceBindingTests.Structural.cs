namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    [Fact]
    public void Structural_ClonedRequestScopes_RetainTheSameCompleteGraph()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);

        // Act
        var clone = scope.Structural();
        var actual = clone.NodeKey(node);

        // Assert
        Assert.Equal(5, actual);
        Assert.Equal(scope.Reference, clone.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
