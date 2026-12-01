namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiplyPositive_CompactScaleMultiplication_PromotesTheOriginalCoefficientBeforeOverflow(
        bool negative
    )
    {
        // Arrange
        var coefficient = negative
            ? Int128.MinValue
            : Int128.MaxValue;

        var input = new CompactInteger(coefficient);
        var expected = (BigInteger)coefficient * 10;

        // Act
        var result = input.MultiplyPositive(10);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MultiplyPositive_CompactScaleMultiplication_DistinguishesTheLastFittingAndFirstOverflowingCoefficient(
        bool negative,
        bool firstOverflow
    )
    {
        // Arrange
        var boundary = negative
            ? Int128.MinValue / 10
            : Int128.MaxValue / 10;

        var coefficient = firstOverflow
            ? boundary
            + (negative
                ? -1
                : 1)
            : boundary;

        var input = new CompactInteger(coefficient);
        var expected = (BigInteger)coefficient * 10;

        // Act
        var result = input.MultiplyPositive(10);

        // Assert
        Assert.Equal(firstOverflow, result.IsExpanded);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MultiplyPositive_ScaleMultiplier_MustBePositive(
        long factor
    )
    {
        // Arrange
        var input = CompactInteger.From(1);

        // Act
        var error = Record.Exception(() => input.MultiplyPositive(factor));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
