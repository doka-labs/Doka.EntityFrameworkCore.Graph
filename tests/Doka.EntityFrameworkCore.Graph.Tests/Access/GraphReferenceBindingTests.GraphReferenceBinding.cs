namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    [Fact]
    public void GraphReferenceBinding_Copied_CompleteNodeReferenceRemainsValidAfterTheProducingContextIsDisposed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);
        context.Dispose();

        // Act
        var copiedError = Record.Exception(node.EnsureValid);

        // Assert
        Assert.Null(copiedError);
        Assert.Equal(5, node.Key);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
