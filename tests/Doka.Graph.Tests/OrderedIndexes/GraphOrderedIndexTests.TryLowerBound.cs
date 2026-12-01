namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Fact]
    public void TryLowerBound_BoundsAndNeighbors_UseTheCompleteOrder()
    {
        // Arrange
        var index = Seed();

        // Act
        var lowerFound = index.TryLowerBound(5, out var lower, CancellationToken.None);
        var upperFound = index.TryUpperBound(5, out var upper, CancellationToken.None);
        var previousFound = index.TryPredecessor(Node(3), out var previous, CancellationToken.None);
        var nextFound = index.TrySuccessor(Node(1), out var next, CancellationToken.None);
        var minimumFound = index.TryMinimum(out var minimum, CancellationToken.None);
        var maximumFound = index.TryMaximum(out var maximum, CancellationToken.None);

        // Assert
        Assert.True(lowerFound && upperFound && previousFound && nextFound && minimumFound && maximumFound);
        Assert.Equal(1L, lower.Reference.Key);
        Assert.Equal(4L, upper.Reference.Key);
        Assert.Equal(1L, previous.Reference.Key);
        Assert.Equal(3L, next.Reference.Key);
        Assert.Equal(2L, minimum.Reference.Key);
        Assert.Equal(4L, maximum.Reference.Key);
    }

    [Fact]
    public void TryLowerBound_BoundAndNeighbor_SeeksDoNotScanTheCompleteIndex()
    {
        // Arrange
        var comparisons = 0;

        // WHY: The synchronous comparer deliberately shares the resettable operation counter with this test.
        // ReSharper disable once AccessToModifiedClosure
        var keys = Comparer<int>.Create((left, right) =>
        {
            comparisons++;

            return left.CompareTo(right);
        });

        var index = Create(keys);
        const int count = 16_384;

        // WHY: Populate distinct values once; the Act counts comparison work rather than machine-dependent time.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var key = 0; key < count; key++)
        {
            index.Set(Node(key + 1), key, CancellationToken.None);
        }

        // Act
        comparisons = 0;
        var found = index.TryLowerBound(count / 2, out var boundary, CancellationToken.None);
        var preceding = index.TryPredecessor(Node(count / 2 + 1), out var previous, CancellationToken.None);
        var following = index.TrySuccessor(Node(count / 2 + 1), out var next, CancellationToken.None);
        var seekComparisons = comparisons;

        // Assert
        Assert.True(found && preceding && following);
        Assert.Equal(count / 2, boundary.SortKey);
        Assert.Equal(count / 2 - 1, previous.SortKey);
        Assert.Equal(count / 2 + 1, next.SortKey);

        // WHY: This loose structural bound distinguishes tree seeks from a full scan without binding to RB layout.
        Assert.InRange(seekComparisons, 1, count / 8);
    }
}
