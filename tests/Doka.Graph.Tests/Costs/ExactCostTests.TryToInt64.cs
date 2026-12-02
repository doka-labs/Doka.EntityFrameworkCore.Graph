namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [InlineData(long.MinValue, -1, false)]
    [InlineData(long.MinValue, 0, true)]
    [InlineData(long.MaxValue, 0, true)]
    [InlineData(long.MaxValue, 1, false)]
    [InlineData(0, 0, true)]
    public void TryToInt64_ProvisionalIntegerProjection_PreservesExactBoundaryAndResetsFailureOutput(
        long boundary,
        int adjustment,
        bool representable
    )
    {
        // Arrange
        var exact = new ExactInteger((BigInteger)boundary + adjustment);

        // Act
        var success = exact.TryToInt64(out var value);

        // Assert
        Assert.Equal(representable, success);
        Assert.Equal(
            representable
                ? boundary
                : 0,
            value);
    }
}
