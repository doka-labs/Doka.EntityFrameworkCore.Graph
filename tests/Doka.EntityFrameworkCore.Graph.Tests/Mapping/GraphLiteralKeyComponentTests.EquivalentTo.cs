namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    [Fact]
    public void EquivalentTo_DifferentSourceLiterals_AreConflictingDeclarations()
    {
        // Arrange
        var first = new GraphLiteralSelection(typeof(LiteralUser), new GraphConstantValue(typeof(byte), (byte)0));
        var second = new GraphLiteralSelection(typeof(LiteralUser), new GraphConstantValue(typeof(byte), (byte)1));

        // Act
        var equal = first.EquivalentTo(second);

        // Assert
        Assert.False(equal);
    }
}
