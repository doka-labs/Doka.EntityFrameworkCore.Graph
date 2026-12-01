namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Range_Excluded_EqualBoundsReturnEmpty(
        bool lowerInclusive,
        bool upperInclusive
    )
    {
        // Arrange
        var index = Seed();

        // Act
        var actual = index
            .Range(
                5,
                lowerInclusive,
                5,
                upperInclusive,
                false,
                new GraphQueryOptions(),
                CancellationToken.None)
            .ToArray();

        // Assert
        Assert.Empty(actual);
    }

    [Fact]
    public void Range_InvertedBounds_AreRejectedBeforeEnumeration()
    {
        // Arrange
        var index = Seed();

        // Act
        var failure = Record.Exception(() => index.Range(
            9,
            true,
            2,
            true,
            false,
            new GraphQueryOptions(),
            CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }
}
