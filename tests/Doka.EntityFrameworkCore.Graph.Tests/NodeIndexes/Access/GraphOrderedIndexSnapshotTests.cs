namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises captured ordered views against a process tree and genuine native SQLite generations.</summary>
public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Preserves duplicate keys, explicit null placement and complete reverse ordering.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task KeysAsync_Enumeration_FindAndRangePreserveConfiguredOrder(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        long[] expected = descending
            ? [4, 2, 3, 1]
            : [1, 2, 3, 4];

        // Act
        var forward = await KeysAsync(fixture.Snapshot.Enumerate(false), cancellationToken);
        var reverse = await KeysAsync(fixture.Snapshot.Enumerate(true), cancellationToken);
        var found = await KeysAsync(fixture.Snapshot.Find(10), cancellationToken);
        var range = await KeysAsync(
            fixture.Snapshot.Range(
                descending
                    ? 20
                    : 10,
                true,
                descending
                    ? 10
                    : 20,
                false,
                false),
            cancellationToken);

        var nulls = await KeysAsync(fixture.Snapshot.Find(null), cancellationToken);

        // Assert
        Assert.Equal(expected, forward);
        Assert.Equal(expected.Reverse(), reverse);
        Assert.Equal<long>([2, 3], found);
        Assert.Equal<long>(
            descending
                ? [4]
                : [2, 3],
            range);

        Assert.Equal<long>([1], nulls);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Finds boundary and neighboring nodes without dropping duplicate-key neighbors.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MinimumAsync_Navigation_PreservesDuplicateTiesAndNullEndpoints(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        var second = new NodeReference<int, long>(fixture.Graph, 2);
        var third = new NodeReference<int, long>(fixture.Graph, 3);

        // Act
        var minimum = await fixture.Snapshot.MinimumAsync(cancellationToken);
        var maximum = await fixture.Snapshot.MaximumAsync(cancellationToken);
        var successor = await fixture.Snapshot.SuccessorAsync(second, cancellationToken);
        var predecessor = await fixture.Snapshot.PredecessorAsync(third, cancellationToken);
        var lower = await fixture.Snapshot.LowerBoundAsync(10, cancellationToken);
        var upper = await fixture.Snapshot.UpperBoundAsync(10, cancellationToken);
        var nullLower = await fixture.Snapshot.LowerBoundAsync(null, cancellationToken);
        var nullUpper = await fixture.Snapshot.UpperBoundAsync(null, cancellationToken);

        // Assert
        Assert.Equal(
            descending
                ? 4
                : 1,
            minimum?.Reference.Key);

        Assert.Equal(
            descending
                ? 1
                : 4,
            maximum?.Reference.Key);

        Assert.Equal(3, successor?.Reference.Key);
        Assert.Equal(2, predecessor?.Reference.Key);
        Assert.Equal(2, lower?.Reference.Key);
        Assert.Equal(
            descending
                ? 1
                : 4,
            upper?.Reference.Key);

        Assert.Equal(1, nullLower?.Reference.Key);
        Assert.Equal(
            descending
                ? null
                : 2,
            nullUpper?.Reference.Key);
    }

    /// <summary>A required absent reference is distinct from an existing node without a neighbor.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessorAsync_MissingAndForeignReferences_AreRejected(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var missing = new NodeReference<int, long>(fixture.Graph, 99);
        var foreign = new NodeReference<int, long>(new GraphReference<int>(fixture.Graph.Domain!, 2), 2);

        // Act
        var absent = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.SuccessorAsync(missing, cancellationToken));

        var wrongGraph = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.PredecessorAsync(foreign, cancellationToken));

        var firstPredecessor = await fixture.Snapshot.PredecessorAsync(
            new NodeReference<int, long>(fixture.Graph, 1),
            cancellationToken);

        // Assert
        Assert.IsType<KeyNotFoundException>(absent);
        Assert.IsType<ArgumentException>(wrongGraph);
        Assert.Null(firstPredecessor);
    }

    /// <summary>Explicit generation retirement cannot turn a stale persistent view into empty success.</summary>
    [Fact]
    public async Task MinimumAsync_RetiredPersistentGeneration_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(false, false, cancellationToken);
        await fixture.DropAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(cancellationToken));

        // Assert
        Assert.IsType<GraphQueryException>(failure);
    }

    /// <summary>Cancellation precedes even a successful process or native navigation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumAsync_Cancellation_IsObservedBeforeNavigation(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(canceled.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
    }

    /// <summary>Uses lexicographic native predicates across nullable and string components.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadAsync_CompositeBounds_PreserveLexicographicOrder(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        using var snapshot = await fixture.CompositeAsync(process, cancellationToken);
        var a = new CompositeKey(10, "a");
        var b = new CompositeKey(10, "b");

        // Act
        var entries = new List<long>();

        // WHY: Keep demand cancellation explicit although ReadAsync already receives this same operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            entries.Add(entry.Reference.Key);
        }

        var found = await snapshot
            .Find(a)
            .CountAsync(cancellationToken);

        var range = await snapshot
            .Range(
                descending
                    ? b
                    : a,
                true,
                descending
                    ? a
                    : b,
                true,
                false)
            .CountAsync(cancellationToken);

        var lower = await snapshot.LowerBoundAsync(a, cancellationToken);
        var upper = await snapshot.UpperBoundAsync(a, cancellationToken);
        var successor = await snapshot.SuccessorAsync(
            new NodeReference<int, long>(fixture.Graph, 3),
            cancellationToken);

        // Assert
        Assert.Equal<long>(
            descending
                ? [4, 2, 3, 5, 1]
                : [1, 3, 5, 2, 4],
            entries);

        Assert.Equal(2, found);
        Assert.Equal(3, range);
        Assert.Equal(3, lower?.Reference.Key);
        Assert.Equal(
            descending
                ? 1
                : 2,
            upper?.Reference.Key);

        Assert.Equal(5, successor?.Reference.Key);
    }

    /// <summary>Disposal rejects deferred terminals while an independent view retains the generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_Disposal_RejectsDeferredReadsWithoutInvalidatingAnotherView(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var host = GraphBinding.Create(fixture.Context, typeof(SnapshotGraph));
        var binding = new GraphNodeIndexBinding<int, long>(
            new GraphExecutionBinding<int>(host, fixture.Graph, null),
            "rank",
            GraphNodeIndexKind.Ordered,
            typeof(long?));

        using var other = fixture.Snapshot.Rebind(binding);
        var deferred = fixture.Snapshot.Enumerate(false);

        // Act
        fixture.Snapshot.Dispose();
        var navigation = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(cancellationToken));

        var terminal = await Record.ExceptionAsync(async () => await deferred.CountAsync(cancellationToken));
        var count = await other
            .Enumerate(false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<ObjectDisposedException>(navigation);
        Assert.IsType<ObjectDisposedException>(terminal);
        Assert.Equal(4, count);
    }

    /// <summary>Both storage forms treat inverted and excluded equal endpoints as empty intersections.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CountAsync_EmptyIntersections_PreserveRangeSemantics(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);

        // Act
        var inverted = await fixture
            .Snapshot
            .Range(
                descending
                    ? 10
                    : 20,
                true,
                descending
                    ? 20
                    : 10,
                true,
                false)
            .CountAsync(cancellationToken);

        var excluded = await fixture
            .Snapshot
            .Range(10, false, 10, true, false)
            .CountAsync(cancellationToken);

        var included = await fixture
            .Snapshot
            .Range(10, true, 10, true, false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, inverted);
        Assert.Equal(0, excluded);
        Assert.Equal(2, included);
    }

    /// <summary>Boundaries retain native value conversion instead of comparing raw CLR integer parameters.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadAsync_ConvertedSortValues_PreserveNativeOrderAndTypedResults(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        using var snapshot = await fixture.ConvertedAsync(process, cancellationToken);

        // Act
        var values = new List<long>();

        // WHY: Keep demand cancellation explicit although ReadAsync already receives this same operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            values.Add(entry.SortKey);
        }

        var lower = await snapshot.LowerBoundAsync(10, cancellationToken);
        var upper = await snapshot.UpperBoundAsync(10, cancellationToken);
        var found = await snapshot
            .Find(10)
            .CountAsync(cancellationToken);

        var range = await snapshot
            .Range(
                descending
                    ? 2
                    : 1,
                true,
                descending
                    ? 1
                    : 2,
                true,
                false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal<long>(
            descending
                ? [2, 10, 1]
                : [1, 10, 2],
            values);

        Assert.Equal(10, lower?.SortKey);
        Assert.Equal(
            descending
                ? 1
                : 2,
            upper?.SortKey);

        Assert.Equal(1, found);
        Assert.Equal(3, range);
    }

    /// <summary>An empty replacement retains the old captured generation without inventing boundary entries.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumAsync_EmptyGeneration_PreservesOldViewAndReturnsNoBoundaries(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        using var empty = await fixture.EmptyAsync(process, cancellationToken);

        // Act
        var minimum = await empty.MinimumAsync(cancellationToken);
        var maximum = await empty.MaximumAsync(cancellationToken);
        var lower = await empty.LowerBoundAsync(10, cancellationToken);
        var count = await empty
            .Enumerate(false)
            .CountAsync(cancellationToken);

        var oldCount = await fixture
            .Snapshot
            .Enumerate(false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Null(minimum);
        Assert.Null(maximum);
        Assert.Null(lower);
        Assert.Equal(0, count);
        Assert.Equal(4, oldCount);
    }

    /// <summary>Failed provisional publication invalidates every rebound view of that generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalidate_InvalidatedPublication_RejectsAllReboundReaders(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        using var other = fixture.Snapshot.Rebind(fixture.Binding());
        var deferred = other.Enumerate(false);

        // Act
        fixture.Snapshot.Invalidate();
        var navigation = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(cancellationToken));

        var terminal = await Record.ExceptionAsync(async () => await deferred.CountAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(navigation)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(terminal)
                .Reason);
    }

    /// <summary>Retirement is refused until every independent persistent reader releases its generation pin.</summary>
    [Fact]
    public async Task Rebind_PersistentPins_RemainUntilEveryViewIsDisposed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(false, false, cancellationToken);
        var binding = fixture.Binding();
        var generation = fixture.Snapshot.Generation;
        Exception? retained;

        // Act
        using (fixture.Snapshot.Rebind(binding))
        {
            fixture.Snapshot.Dispose();
            retained = Record.Exception(() =>
                GraphNodeIndexReaderPins<int, long>.RequireQuiescent(binding, generation));
        }

        var released = Record.Exception(() =>
            GraphNodeIndexReaderPins<int, long>.RequireQuiescent(binding, generation));

        // Assert
        Assert.IsType<GraphQueryException>(retained);
        Assert.Null(released);
    }

    private static async Task<List<long>> KeysAsync(
        GraphNodeIndexQuery<GraphOrderedEntry<int, long, long?>> query,
        CancellationToken cancellationToken
    )
    {
        var keys = new List<long>();

        // WHY: Preserve the explicit consumer-demand token while ReadAsync also captures the operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(row.Reference.Key);
        }

        return keys;
    }
}
