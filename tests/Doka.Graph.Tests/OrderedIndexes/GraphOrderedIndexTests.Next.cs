namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Next_MutationSequences_PreserveIndependentReferenceOrder(
        bool descending
    )
    {
        // Arrange
        var keys = descending
            ? Comparer<int>.Create(static (left, right) => right.CompareTo(left))
            : Comparer<int>.Default;

        var index = Create(keys);
        var reference = new Dictionary<long, int>();
        List<long[]> expected = [];
        List<long[]> actual = [];
        var random = new Random(51971);

        // Act
        // WHY: A deterministic stateful sequence exercises replacement and RB deletion across prior mutations.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var step = 0; step < 600; step++)
        {
            var node = random.Next(1, 121);

            if (random.Next(4) is 0)
            {
                reference.Remove(node);
                index.Remove(Node(node), CancellationToken.None);
            }
            else
            {
                var key = random.Next(-9, 10);
                reference[node] = key;
                index.Set(Node(node), key, CancellationToken.None);
            }

            expected.Add(
                reference
                    .OrderBy(pair => pair.Value, keys)
                    .ThenBy(pair => pair.Key)
                    .Select(pair => pair.Key)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

            actual.Add(
                index
                    .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
                    .Select(entry => entry.Reference.Key)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }

        // Assert
        Assert.Equal(expected.Count, actual.Count);

        // WHY: Each captured state is compared in order after the single mutation-sequence Act phase.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var step = 0; step < expected.Count; step++)
        {
            Assert.Equal(expected[step], actual[step]);
        }
    }
}
