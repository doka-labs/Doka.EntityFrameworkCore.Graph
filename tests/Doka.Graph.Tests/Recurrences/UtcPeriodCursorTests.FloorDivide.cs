namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    [Theory]
    [InlineData(-7, 3, -3)]
    [InlineData(-6, 3, -2)]
    [InlineData(-1, 3, -1)]
    [InlineData(0, 3, 0)]
    [InlineData(7, 3, 2)]
    public void FloorDivide_IndexDivision_UsesMathematicalFloorForNegativeDifferences(
        long numerator,
        long denominator,
        long expected
    )
    {
        // Arrange
        var input = (Int128)numerator;

        // Act
        var result = GraphRecurrenceContribution.FloorDivide(input, denominator);

        // Assert
        Assert.Equal(expected, result);
    }
}
