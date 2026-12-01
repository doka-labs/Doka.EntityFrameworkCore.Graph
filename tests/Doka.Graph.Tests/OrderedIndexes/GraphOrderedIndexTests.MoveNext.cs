namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Fact]
    public void MoveNext_ClonedPublication_PreservesOldReaderWhileOriginalChanges()
    {
        // Arrange
        var index = Seed();
        var fixedIndex = index.Clone(CancellationToken.None);
        using var reader = fixedIndex
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .GetEnumerator();

        List<long> actual = [];

        // Act
        reader.MoveNext();
        actual.Add(reader.Current.Reference.Key);
        index.Set(Node(2), 50, CancellationToken.None);
        index.Remove(Node(3), CancellationToken.None);

        while (reader.MoveNext())
        {
            actual.Add(reader.Current.Reference.Key);
        }

        // Assert
        Assert.Equal(new long[] { 2, 1, 3, 4 }, actual);
        Assert.Equal(4, fixedIndex.Count);
        Assert.Equal(3, index.Count);
    }

    [Fact]
    public void MoveNext_MutatingTheLiveOwner_CannotProduceMixedEnumeration()
    {
        // Arrange
        var index = Seed();
        using var reader = index
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .GetEnumerator();

        // Act
        reader.MoveNext();
        index.Set(Node(5), 3, CancellationToken.None);

        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Fact]
    public void MoveNext_CancellationAfterConsumerPause_DoesNotPoisonOwner()
    {
        // Arrange
        var index = Seed();
        using var cancellation = new CancellationTokenSource();
        using var reader = index
            .Enumerate(false, new GraphQueryOptions(), cancellation.Token)
            .GetEnumerator();

        // Act
        reader.MoveNext();
        cancellation.Cancel();

        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());
        index.Set(Node(5), 7, CancellationToken.None);
        var retained = index.TryGet(Node(5), out _, CancellationToken.None);

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.True(retained);
    }

    [Fact]
    public void MoveNext_Examined_WorkBudgetStopsBeforeYieldingAnUnaccountedEntry()
    {
        // Arrange
        var index = Seed();
        using var reader = index
            .Enumerate(
                false,
                new GraphQueryOptions { MaxExaminedTransitions = 0 },
                CancellationToken.None)
            .GetEnumerator();

        // Act
        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
    }

    [Fact]
    public void MoveNext_RetainedBudget_IncludesTraversalStorageBeyondTheCursor()
    {
        // Arrange
        var index = Seed();
        using var reader = index
            .Enumerate(
                false,
                new GraphQueryOptions { MaxRetainedSearchStates = 1 },
                CancellationToken.None)
            .GetEnumerator();

        // Act
        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());
        index.Set(Node(5), 10, CancellationToken.None);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(5, index.Count);
    }

    [Fact]
    public void MoveNext_SharedExecutionScope_RetainsWorkConsumedBeforeIndexNavigation()
    {
        // Arrange
        var index = Seed();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 100,
            },
            CancellationToken.None);

        scope.AcquireTransition();
        using var reader = index
            .Find(5, scope, CancellationToken.None)
            .GetEnumerator();

        // Act
        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void MoveNext_FailedQueryNavigation_RestoresScopeBeforeLaterMutation()
    {
        // Arrange
        var index = Seed();
        using var reader = index
            .Enumerate(
                false,
                new GraphQueryOptions { MaxExaminedTransitions = 0 },
                CancellationToken.None)
            .GetEnumerator();

        // Act
        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => reader.MoveNext());
        index.Set(Node(5), 7, CancellationToken.None);
        var found = index.TryGet(Node(5), out var added, CancellationToken.None);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.True(found);
        Assert.Equal(7, added.SortKey);
        Assert.Equal(5, index.Count);
    }
}
