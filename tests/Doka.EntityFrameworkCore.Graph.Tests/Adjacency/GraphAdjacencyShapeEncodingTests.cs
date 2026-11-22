namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks one model-owned complete shape encoding for all relational adapters.</summary>
public sealed class GraphAdjacencyShapeEncodingTests
{
    /// <summary>Shares document and digest encoding for repeated consumers of one immutable model shape.</summary>
    [Fact]
    public void For_SameShapeIdentity_ReusesOneCompleteEncoding()
    {
        // Arrange
        var shape = new GraphStorageShape(4, "{\"version\":4}", "01020A");

        // Act
        var first = GraphRelationalAdjacencyShape.For(shape);
        var second = GraphRelationalAdjacencyShape.For(shape);

        // Assert
        Assert.Same(first, second);
        Assert.Equal(4, first.Format);
        Assert.Equal(Encoding.UTF8.GetBytes(shape.Document), first.Document);
        Assert.Equal(new byte[] { 1, 2, 10 }, first.Digest);
    }

    /// <summary>Keeps independently owned model shapes from sharing mutable transport buffers.</summary>
    [Fact]
    public void For_EqualDocumentsWithDistinctModelOwners_KeepIndependentBuffers()
    {
        // Arrange
        var firstShape = new GraphStorageShape(4, "{\"version\":4}", "01020A");
        var secondShape = firstShape with { };

        // Act
        var first = GraphRelationalAdjacencyShape.For(firstShape);
        var second = GraphRelationalAdjacencyShape.For(secondShape);

        // Assert
        Assert.NotSame(first, second);
        Assert.Equal(first.Document, second.Document);
        Assert.NotSame(first.Document, second.Document);
        Assert.NotSame(first.Digest, second.Digest);
    }
}
