namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    /// <summary>Charges terminal navigation to the caller ledger and releases every traversal reservation.</summary>
    [Fact]
    public void TryMinimum_ScopedTerminals_ShareBudgetsAndReleaseScratch()
    {
        // Arrange
        var index = Create(Comparer<int>.Default);
        index.Set(Node(1), 1, CancellationToken.None);
        index.Set(Node(2), 2, CancellationToken.None);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 32,
                MaxExaminedTransitions = 100,
            },
            CancellationToken.None);

        // Act
        var minimumFound = index.TryMinimum(scope, CancellationToken.None, out var minimum);
        var successorFound = index.TrySuccessor(Node(1), scope, CancellationToken.None, out var successor);
        var lowerFound = index.TryLowerBound(2, scope, CancellationToken.None, out var lower);

        // Assert
        Assert.True(minimumFound && successorFound && lowerFound);
        Assert.Equal(Node(1), minimum.Reference);
        Assert.Equal(Node(2), successor.Reference);
        Assert.Equal(Node(2), lower.Reference);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.True(scope.ExaminedTransitions > 0);
    }

    [Fact]
    public void TryMinimum_EmptyIndex_ReportsAbsenceWithoutSuccessfulDefaultEntries()
    {
        // Arrange
        var index = Create(Comparer<int>.Default);

        // Act
        var minimum = index.TryMinimum(out _, CancellationToken.None);
        var maximum = index.TryMaximum(out _, CancellationToken.None);
        var lower = index.TryLowerBound(1, out _, CancellationToken.None);
        var upper = index.TryUpperBound(1, out _, CancellationToken.None);
        var lookup = index.TryGet(Node(1), out _, CancellationToken.None);
        var results = index
            .Find(1, new GraphQueryOptions(), CancellationToken.None)
            .ToArray();

        // Assert
        Assert.False(minimum || maximum || lower || upper || lookup);
        Assert.Empty(results);
    }
}
