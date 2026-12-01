namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Equals_EqualLargeNativeIntegers_HaveNumericEqualityAndCompatibleHashes(
        bool compact
    )
    {
        // Arrange
        const long value = long.MaxValue;

        // Act
        var result = compact
            ? (Equal: CompactInteger
                    .From(value)
                    .Equals(CompactInteger.From(value)),
                LeftHash: CompactInteger
                    .From(value)
                    .GetHashCode(), RightHash: CompactInteger
                    .From(value)
                    .GetHashCode())
            : (Equal: ExactInteger
                    .From(value)
                    .Equals(ExactInteger.From(value)),
                LeftHash: ExactInteger
                    .From(value)
                    .GetHashCode(), RightHash: ExactInteger
                    .From(value)
                    .GetHashCode());

        // Assert
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }
}
