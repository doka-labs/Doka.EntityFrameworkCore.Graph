namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Negate_NegatingNativeLongMinimum_PreservesItsExactPositiveMagnitude(
        bool compact
    )
    {
        // Arrange
        const long input = long.MinValue;
        var expected = BigInteger.One << 63;

        // Act
        var value = compact
            ? CompactInteger
                .From(input)
                .Negate()
                .Value
            : ExactInteger
                .From(input)
                .Negate()
                .Value;

        // Assert
        Assert.Equal(expected, value);
    }

    [Fact]
    public void Negate_CompactMinimumNegation_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);

        // Act
        var result = input.Negate();

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }
}
