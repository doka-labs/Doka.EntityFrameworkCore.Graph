namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies public optional-index paths against the explicitly selected native engines.</summary>
public sealed partial class ProviderNodeIndexTests
{
    private static readonly long[] s_initial = [1, 2, 3, 5];
    private static readonly long[] s_changedKd = [4, 3, 5, 1];
    private static readonly long[] s_changedOrdered = [4, 3, 5, 1];
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Uses the shared native server inventory and isolated databases.</summary>
    public ProviderNodeIndexTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets every expressly selected engine crossed with both storage and visibility forms.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = ProviderTarget.Selected();

            // WHY: Preserve the native target catalog order while expanding its four independent model profiles.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, false);
                cases.Add(targets[index].Alias, false, true);
                cases.Add(targets[index].Alias, true, false);
                cases.Add(targets[index].Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Checks inclusive geometry, exact ties, nullable composite keys and complete navigation.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task KdKeysAsync_PublicQueries_PreserveGeometryScopeAndCompositeOrder(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var kd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var ordered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var graph = fixture.Graph.Reference;
        var orderedQuery = ordered.Enumerate(false);

        // Act
        var nearest = await KdKeysAsync(kd.Nearest(new double[] { 0, 0 }, 3), cancellationToken);
        var radius = await KdKeysAsync(kd.WithinRadius(new double[] { 0, 0 }, 5), cancellationToken);
        var box = await KdKeysAsync(
            kd.WithinRange(new double[] { -1, -1 }, new double[] { 4, 5 }),
            cancellationToken);

        var inspectionCount = await kd
            .Inspect()
            .CountAsync(cancellationToken);

        var all = await OrderedKeysAsync(orderedQuery, cancellationToken);
        var reverse = await OrderedKeysAsync(ordered.Enumerate(true), cancellationToken);
        var equal = await OrderedKeysAsync(ordered.Find(new SortKey(10, 1)), cancellationToken);
        var range = await OrderedKeysAsync(
            ordered.Range(
                new SortKey(10, 1),
                true,
                new SortKey(20, 1),
                false,
                false),
            cancellationToken);

        var minimum = await ordered.MinimumAsync(cancellationToken);
        var maximum = await ordered.MaximumAsync(cancellationToken);
        var predecessor = await ordered.PredecessorAsync(new NodeReference<int, long>(graph, 3), cancellationToken);
        var successor = await ordered.SuccessorAsync(new NodeReference<int, long>(graph, 2), cancellationToken);
        var lower = await ordered.LowerBoundAsync(new SortKey(10, 1), cancellationToken);
        var upper = await ordered.UpperBoundAsync(new SortKey(10, 1), cancellationToken);
        var page = await orderedQuery.ToPageAsync(new GraphPageRequest.Offset(1, 2, true), cancellationToken);
        var next = await orderedQuery.ToPageAsync(
            new GraphPageRequest.Seek(page.After, SeekDirection.Forward, 2),
            cancellationToken);

        var foreign = await fixture
            .Context
            .Set<Node>()
            .CountAsync(row => row.GraphId == 2, cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2, 3 }, nearest);
        Assert.Equal(new long[] { 1, 2, 3 }, radius);
        Assert.Equal(new long[] { 1, 2, 3 }, box);
        Assert.Equal(4, inspectionCount);
        Assert.Equal(s_initial, all);
        Assert.Equal(new long[] { 5, 3, 2, 1 }, reverse);
        Assert.Equal(new long[] { 2, 3 }, equal);
        Assert.Equal(new long[] { 2, 3 }, range);
        Assert.Equal(1, minimum?.Reference.Key);
        Assert.Equal(5, maximum?.Reference.Key);
        Assert.Equal(2, predecessor?.Reference.Key);
        Assert.Equal(3, successor?.Reference.Key);
        Assert.Equal(2, lower?.Reference.Key);
        Assert.Equal(5, upper?.Reference.Key);
        Assert.Equal(new long[] { 2, 3 }, page.Items.Select(entry => entry.Reference.Key));
        Assert.Equal(4, page.TotalCount);
        Assert.Equal(new long[] { 5 }, next.Items.Select(entry => entry.Reference.Key));
        Assert.Equal(1, foreign);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Host changes preserve fixed generations and synchronously publish all changed input families.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ChangeAsync_CoordinatedHost_SavePreservesVisibilityAndOldReaders(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var oldKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var oldOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        await fixture.ChangeAsync(cancellationToken);
        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var currentKdKeys = await KdKeysAsync(currentKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var currentOrder = await OrderedKeysAsync(currentOrdered.Enumerate(false), cancellationToken);
        using var refreshedKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var refreshedOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var refreshedKdKeys = await KdKeysAsync(refreshedKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var refreshedOrder = await OrderedKeysAsync(refreshedOrdered.Enumerate(false), cancellationToken);
        var previousKdKeys = await KdKeysAsync(oldKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var previousOrder = await OrderedKeysAsync(oldOrdered.Enumerate(false), cancellationToken);

        // Assert
        Assert.Equal(
            synchronous
                ? s_changedKd
                : s_initial,
            currentKdKeys);

        Assert.Equal(
            synchronous
                ? s_changedOrdered
                : s_initial,
            currentOrder);

        Assert.Equal(s_changedKd, refreshedKdKeys);
        Assert.Equal(s_changedOrdered, refreshedOrder);
        Assert.Equal(s_initial, previousKdKeys);
        Assert.Equal(s_initial, previousOrder);
        Assert.NotEqual(oldKd.Generation, refreshedKd.Generation);
        Assert.NotEqual(oldOrdered.Generation, refreshedOrdered.Generation);
    }

    /// <summary>Host savepoint rollback cannot leave current process or database views over newer inputs.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ChangeAsync_HostSavepointRollback_RestoresSourceAndCurrentIndexViews(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        await fixture.Transaction.CreateSavepointAsync("before_index_host_change", cancellationToken);

        // Act
        await fixture.ChangeAsync(cancellationToken);
        await fixture.Transaction.RollbackToSavepointAsync("before_index_host_change", cancellationToken);
        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(currentKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var orderedKeys = await OrderedKeysAsync(currentOrdered.Enumerate(false), cancellationToken);
        var persisted = await fixture
            .Context
            .Set<Node>()
            .SingleAsync(
                row => row.GraphId == 1 && row.Id == 1,
                cancellationToken);

        // Assert
        Assert.Equal(s_initial, kdKeys);
        Assert.Equal(s_initial, orderedKeys);
        Assert.Equal(0, persisted.X);
        Assert.Null(persisted.Rank);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Direct SQL Graph mutations use the same live-index maintenance contract as Host saves.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReplaceAsync_DirectGraphMutation_RespectsFixedAndSynchronousVisibility(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        var changed = await fixture
            .Graph
            .Mutations()
            .Node(1)
            .WithData(s_values)
            .ReplaceAsync(new Values(50, 50, 30, 1, true), cancellationToken);

        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(currentKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var orderedKeys = await OrderedKeysAsync(currentOrdered.Enumerate(false), cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(
            synchronous
                ? [2, 3, 5, 1]
                : s_initial,
            kdKeys);

        Assert.Equal(
            synchronous
                ? [2, 3, 5, 1]
                : s_initial,
            orderedKeys);

        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>A deterministic exhausted work budget cannot replace either complete existing generation.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RefreshAsync_Failed_RefreshPreservesBothPublications(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var bounded = fixture.Graph.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        // Act
        var kdFailure = await Record.ExceptionAsync(() => bounded
            .KdIndex("spatial")
            .RefreshAsync(cancellationToken));

        var orderedFailure = await Record.ExceptionAsync(() => bounded
            .OrderedIndex<SortKey>("ordered")
            .RefreshAsync(cancellationToken));

        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(currentKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var orderedKeys = await OrderedKeysAsync(currentOrdered.Enumerate(false), cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(kdFailure);
        Assert.IsType<GraphBudgetExceededException>(orderedFailure);
        Assert.Equal(initialKd.Generation, currentKd.Generation);
        Assert.Equal(initialOrdered.Generation, currentOrdered.Generation);
        Assert.Equal(s_initial, kdKeys);
        Assert.Equal(s_initial, orderedKeys);
    }

    private static Task<long[]> KdKeysAsync(
        GraphNodeIndexQuery<GraphKdMatch<int, long>> query,
        CancellationToken cancellationToken
    ) => KeysAsync(query, static row => row.Node.Key, cancellationToken);

    private static Task<long[]> OrderedKeysAsync(
        GraphNodeIndexQuery<GraphOrderedEntry<int, long, SortKey>> query,
        CancellationToken cancellationToken
    ) => KeysAsync(query, static row => row.Reference.Key, cancellationToken);

    private static async Task<long[]> KeysAsync<TResult>(
        GraphNodeIndexQuery<TResult> query,
        Func<TResult, long> key,
        CancellationToken cancellationToken
    )
    {
        var keys = new List<long>();

        // WHY: ReadAsync already receives this token; retain explicit demand cancellation without a linked token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(key(row));
        }

        return [.. keys];
    }
}
