namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(long.MinValue, long.MaxValue, -1, false)]
    [InlineData(long.MinValue, long.MaxValue, -1, true)]
    [InlineData(long.MaxValue, long.MinValue, 1, false)]
    [InlineData(long.MaxValue, long.MinValue, 1, true)]
    [InlineData(7, 7, 0, false)]
    [InlineData(7, 7, 0, true)]
    public void CompareTo_IntegerOrdering_MatchesTheMathematicalOrder(
        long left,
        long right,
        int expected,
        bool compact
    )
    {
        // Arrange
        var first = left;
        var second = right;

        // Act
        var result = compact
            ? CompactInteger
                .From(first)
                .CompareTo(CompactInteger.From(second))
            : ExactInteger
                .From(first)
                .CompareTo(ExactInteger.From(second));

        // Assert
        Assert.Equal(expected, Math.Sign(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareTo_AnUnrepresentableLargerCandidate_RemainsComparableWithoutInvalidatingASmallerResult(
        bool compact
    )
    {
        // Arrange
        const long largePrefix = long.MaxValue;
        const long smaller = 7;

        // Act
        var result = compact
            ? CompactInteger
                .From(smaller)
                .CompareTo(
                    CompactInteger
                        .From(largePrefix)
                        .Add(CompactInteger.From(1)))
            : ExactInteger
                .From(smaller)
                .CompareTo(
                    ExactInteger
                        .From(largePrefix)
                        .Add(ExactInteger.From(1)));

        // Assert
        Assert.True(result < 0);
    }

    [Fact]
    public void CompareTo_SmallAndExpandedIntegerRepresentations_HaveNumericEqualityAndCompatibleHashing()
    {
        // Arrange
        var small = CompactInteger.From(42);
        var expanded = CompactInteger.FromBigInteger(new BigInteger(42));

        // Act
        var result = (Order: small.CompareTo(expanded), Equal: small.Equals(expanded),
            SmallHash: small.GetHashCode(), ExpandedHash: expanded.GetHashCode());

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.SmallHash, result.ExpandedHash);
    }

    [Fact]
    public void CompareTo_ExpandedAndSmallIntegerComparison_PreservesMagnitudeInBothDirections()
    {
        // Arrange
        var large = CompactInteger.FromBigInteger(BigInteger.One << 130);
        var small = CompactInteger.From(long.MaxValue);

        // Act
        var result = (Forward: large.CompareTo(small), Reverse: small.CompareTo(large));

        // Assert
        Assert.True(result.Forward > 0);
        Assert.True(result.Reverse < 0);
    }

    [Fact]
    public void CompareTo_ExpandedNegativeInteger_OrdersBelowNativeMinimumInBothComparisonDirections()
    {
        // Arrange
        var expanded = CompactInteger.FromBigInteger(-(BigInteger.One << 130));
        var native = CompactInteger.From(long.MinValue);

        // Act
        var result = (Forward: expanded.CompareTo(native), Reverse: native.CompareTo(expanded));

        // Assert
        Assert.True(result.Forward < 0);
        Assert.True(result.Reverse > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareTo_AnUnrepresentableSmallDifference_StillOrdersExactlyBeforeFinalProjection(
        bool compact
    )
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(large)
                .Subtract(CompactDecimal.From(tiny))
                .CompareTo(CompactDecimal.From(large))
            : ExactDecimal
                .From(large)
                .Subtract(ExactDecimal.From(tiny))
                .CompareTo(ExactDecimal.From(large));

        // Assert
        Assert.True(result < 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareTo_SameScaleDecimalOrdering_KeepsTheSignificantSignAndMagnitude(
        bool compact
    )
    {
        // Arrange
        const decimal first = -1.25m;
        const decimal second = 1.25m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(first)
                .CompareTo(CompactDecimal.From(second))
            : ExactDecimal
                .From(first)
                .CompareTo(ExactDecimal.From(second));

        // Assert
        Assert.True(result < 0);
    }
}
