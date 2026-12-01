namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void EnumerateRadius_StreamingComparerFailure_PreservesOriginalExceptionAndReleasesRetainedStates()
    {
        // Arrange
        var fail = false;
        var original = new InvalidOperationException("Comparer probe.");

        // WHY: The failure flag deliberately changes after construction to probe the streaming comparer path.
        // ReSharper disable once AccessToModifiedClosure
        var order = Comparer<NodeReference<int, int>>.Create((left, right) => fail
            ? throw original
            : left.Key.CompareTo(right.Key));

        var index = new GraphKdIndex<int, int>(
            1,
            [Point(1, 0), Point(2, 0), Point(3, 0)],
            order,
            s_equality,
            CancellationToken.None);

        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 30 },
            CancellationToken.None);

        fail = true;

        // Act
        var failure = Record.Exception(() => index
            .EnumerateRadius(new double[] { 0 }, 1, scope)
            .ToArray());

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
