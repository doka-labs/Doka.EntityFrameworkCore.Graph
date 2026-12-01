namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Select_Ranges_RespectBothEndpointFlagsAndDirection(
        bool lowerInclusive,
        bool upperInclusive,
        bool reverse
    )
    {
        // Arrange
        var index = Seed();
        var source = new[] { (Id: 1L, Key: 5), (Id: 2L, Key: 2), (Id: 3L, Key: 5), (Id: 4L, Key: 9) };
        var ordered = source
            .Where(pair => (pair.Key > 2 || (lowerInclusive && pair.Key == 2))
                && (pair.Key < 5 || (upperInclusive && pair.Key == 5)))
            .OrderBy(pair => pair.Key)
            .ThenBy(pair => pair.Id)
            .Select(pair => pair.Id)
            .ToArray();

        var expected = reverse
            ? ordered
                .Reverse()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : ordered;

        // Act
        var actual = index
            .Range(
                2,
                lowerInclusive,
                5,
                upperInclusive,
                reverse,
                new GraphQueryOptions(),
                CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Select_DuplicateKeyLookup_PreservesEveryDistinctReference()
    {
        // Arrange
        var index = Seed();

        // Act
        var result = index
            .Find(5, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.Equal(new long[] { 1, 3 }, result);
        Assert.Equal(4, index.Count);
    }
}
