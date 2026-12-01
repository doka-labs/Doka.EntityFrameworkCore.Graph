namespace Doka.Graph.Tests;

public sealed partial class GraphDurationContributionTests
{
    [Fact]
    public void EvaluateTicks_WideArithmetic_DoesNotBorrowScalarOverflowBounds()
    {
        // Arrange
        var shift = (BigInteger)Int128.MaxValue * 100;
        var function = new GraphDurationFunction(1, -2, 3);

        // Act
        var actual = GraphDurationArithmetic.EvaluateTicks(in function, BigInteger.Zero, shift);

        // Assert
        Assert.Equal((1 + 2 * shift + 2) / 3, actual);
    }
}
