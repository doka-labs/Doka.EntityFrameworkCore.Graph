namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Fact]
    public void Add_CompactPositiveAddition_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MaxValue);
        var one = CompactInteger.From(1);

        // Act
        var result = input.Add(one);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }

    [Fact]
    public void Add_CompactNegativeAddition_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);
        var minusOne = CompactInteger.From(-1);

        // Act
        var result = input.Add(minusOne);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(-(BigInteger.One << 127) - BigInteger.One, result.Value);
    }

    [Fact]
    public void Add_DecimalAlignment_PromotesToTheLiteral187BitCoefficient()
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;
        var expected = BigInteger.Pow(10, 56) + BigInteger.One;

        // Act
        var result = CompactDecimal
            .From(large)
            .Add(CompactDecimal.From(tiny));

        // Assert
        Assert.True(result.Coefficient.IsExpanded);
        Assert.Equal(28, result.Scale);
        Assert.Equal(expected, result.Coefficient.Value);
    }
}
