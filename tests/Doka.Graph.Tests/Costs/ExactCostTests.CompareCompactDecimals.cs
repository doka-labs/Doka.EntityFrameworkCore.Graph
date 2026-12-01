namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareCompactDecimals_DifferentDecimalScales_HaveNumericEqualityAndCompatibleHashing(
        bool compact
    )
    {
        // Arrange
        const decimal first = 1.0m;
        const decimal second = 1.0000m;

        // Act
        var result = compact
            ? CompareCompactDecimals(CompactDecimal.From(first), CompactDecimal.From(second))
            : CompareExactDecimals(ExactDecimal.From(first), ExactDecimal.From(second));

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareCompactDecimals_BothSignsAndDifferentScalesOfZero_HaveTheSameNumericMeaning(
        bool compact
    )
    {
        // Arrange
        var negativeZero = new decimal(0, 0, 0, true, 28);

        // Act
        var result = compact
            ? CompareCompactDecimals(CompactDecimal.From(negativeZero), default)
            : CompareExactDecimals(ExactDecimal.From(negativeZero), default);

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }

    [Fact]
    public void CompareCompactDecimals_SmallAndExpandedDecimalCoefficients_CompareWithTheSameNumericHash()
    {
        // Arrange
        var small = CompactDecimal.From(1.25m);
        var expanded = new CompactDecimal(CompactInteger.FromBigInteger(12500), 4);

        // Act
        var result = CompareCompactDecimals(small, expanded);

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }
}
