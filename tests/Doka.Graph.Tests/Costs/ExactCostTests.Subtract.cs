namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Fact]
    public void Subtract_CompactPositiveSubtraction_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MaxValue);
        var minusOne = CompactInteger.From(-1);

        // Act
        var result = input.Subtract(minusOne);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }

    [Fact]
    public void Subtract_CompactNegativeSubtraction_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);
        var one = CompactInteger.From(1);

        // Act
        var result = input.Subtract(one);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(-(BigInteger.One << 127) - BigInteger.One, result.Value);
    }

    [Fact]
    public void Subtract_CompactMinimumSubtractingItself_DoesNotNeedAnOverflowingIntermediateNegation()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);

        // Act
        var result = input.Subtract(input);

        // Assert
        Assert.False(result.IsExpanded);
        Assert.Equal(BigInteger.Zero, result.Value);
    }
}
