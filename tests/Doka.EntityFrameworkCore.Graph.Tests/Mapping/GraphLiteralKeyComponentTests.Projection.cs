namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    [Fact]
    public void Projection_Canonical_SplitRemainsStrictWhenASourceComponentCanBeLiteral()
    {
        // Arrange
        var parameter = Expression.Parameter(typeof(LiteralUser), "row");

        // Act
        var error = Record.Exception(() => GraphKeyExpressionShape.Projection(Expression.Constant((byte)0), parameter));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }
}
