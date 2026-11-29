namespace Doka.Graph.Tests;

/// <summary>Checks ordered operations against independent finite sorted reference data.</summary>
public sealed class GraphOrderedIndexTests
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
        var expected = new List<long[]>();
        var actual = new List<long[]>();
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
    public void MoveNext_ClonedPublication_PreservesOldReaderWhileOriginalChanges()
    {
        // Arrange
        var index = Seed();
        var fixedIndex = index.Clone(CancellationToken.None);
        using var reader = fixedIndex
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .GetEnumerator();

        var actual = new List<long>();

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
    public void Set_ExplicitNullOrderAndDuplicateNullKeys_RemainValid()
    {
        // Arrange
        var index = new GraphOrderedIndex<long, long, string?>(
            new GraphReference<long>(7),
            Comparer<string?>.Create(static (left, right) => StringComparer.Ordinal.Compare(left, right)),
            NodeOrder(),
            EqualityComparer<NodeReference<long, long>>.Default,
            EqualityComparer<long>.Default);

        // Act
        index.Set(Node(3), null, CancellationToken.None);
        index.Set(Node(1), "b", CancellationToken.None);
        index.Set(Node(2), null, CancellationToken.None);
        var actual = index
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.Equal(new long[] { 2, 3, 1 }, actual);
    }

    [Fact]
    public void TryPredecessor_MissingRequiredNeighborReference_IsDistinctFromNoNeighbor()
    {
        // Arrange
        var index = Seed();

        // Act
        var absentNeighbor = index.TryPredecessor(Node(2), out _, CancellationToken.None);
        var missingReference = Record.Exception(() => index.TryPredecessor(Node(99), out _, CancellationToken.None));

        // Assert
        Assert.False(absentNeighbor);
        Assert.IsType<KeyNotFoundException>(missingReference);
    }

    [Fact]
    public void Set_CanceledMutation_LeavesTheExistingIndexUntouched()
    {
        // Arrange
        var index = Seed();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act
        var cancellationToken = cancellation.Token;
        var failure = Record.Exception(() => index.Set(Node(1), -100, cancellationToken));
        index.TryGet(Node(1), out var retained, CancellationToken.None);

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(5, retained.SortKey);
        Assert.Equal(4, index.Count);
    }

    [Fact]
    public void Set_ForeignGraphReference_IsRejectedBeforeAnyChange()
    {
        // Arrange
        var index = Seed();
        var foreign = new NodeReference<long, long>(new GraphReference<long>(8), 1);

        // Act
        var failure = Record.Exception(() => index.Set(foreign, 10, CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(4, index.Count);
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

    [Fact]
    public void Set_RejectedReplacement_PreservesPriorEntryAndReferenceLookup()
    {
        // Arrange
        var index = new GraphOrderedIndex<long, long, int>(
            new GraphReference<long>(7),
            Comparer<int>.Default,
            Comparer<NodeReference<long, long>>.Create(static (_, _) => 0),
            EqualityComparer<NodeReference<long, long>>.Default,
            EqualityComparer<long>.Default);

        index.Set(Node(1), 1, CancellationToken.None);
        index.Set(Node(2), 2, CancellationToken.None);

        // Act
        var failure = Record.Exception(() => index.Set(Node(1), 2, CancellationToken.None));
        var found = index.TryGet(Node(1), out var retained, CancellationToken.None);
        var actual = index
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(found);
        Assert.Equal(1, retained.SortKey);
        Assert.Equal(2, index.Count);
        Assert.Equal(new long[] { 1, 2 }, actual);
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

    private static GraphOrderedIndex<long, long, int> Seed()
    {
        var index = Create(Comparer<int>.Default);
        index.Set(Node(1), 5, CancellationToken.None);
        index.Set(Node(2), 2, CancellationToken.None);
        index.Set(Node(3), 5, CancellationToken.None);
        index.Set(Node(4), 9, CancellationToken.None);

        return index;
    }

    private static GraphOrderedIndex<long, long, int> Create(
        IComparer<int> keys
    ) => new(
        new GraphReference<long>(7),
        keys,
        NodeOrder(),
        EqualityComparer<NodeReference<long, long>>.Default,
        EqualityComparer<long>.Default);

    private static Comparer<NodeReference<long, long>> NodeOrder()
        => Comparer<NodeReference<long, long>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private static NodeReference<long, long> Node(
        long key
    ) => new(new GraphReference<long>(7), key);
}
