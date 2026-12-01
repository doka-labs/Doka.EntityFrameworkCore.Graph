namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies genuine public index activation, Host writes, failure and rollback on SQLite.</summary>
public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    private static readonly long[] s_initialKd = [1, 2];
    private static readonly long[] s_initialOrdered = [2, 1];
    private static readonly long[] s_changedKd = [3, 1];
    private static readonly long[] s_changedOrdered = [1, 3];
    private static readonly double[] s_origin = [0, 0];

    /// <summary>Separates fixed from synchronous visibility without mutating previously opened snapshots.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ChangeAsync_Saved_ChangesRespectVisibilityAndRetainOldSnapshots(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var oldKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var oldOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        await fixture.ChangeAsync(cancellationToken);
        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var currentKdKeys = await KdKeysAsync(currentKd, cancellationToken);
        var currentOrderedKeys = await OrderedKeysAsync(currentOrdered, cancellationToken);
        using var renewedKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var renewedOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var renewedKdKeys = await KdKeysAsync(renewedKd, cancellationToken);
        var renewedOrderedKeys = await OrderedKeysAsync(renewedOrdered, cancellationToken);
        var oldKdKeys = await KdKeysAsync(oldKd, cancellationToken);
        var oldOrderedKeys = await OrderedKeysAsync(oldOrdered, cancellationToken);

        // Assert
        Assert.Equal(
            synchronous
                ? s_changedKd
                : s_initialKd,
            currentKdKeys);

        Assert.Equal(
            synchronous
                ? s_changedOrdered
                : s_initialOrdered,
            currentOrderedKeys);

        Assert.Equal(s_changedKd, renewedKdKeys);
        Assert.Equal(s_changedOrdered, renewedOrderedKeys);
        Assert.Equal(s_initialKd, oldKdKeys);
        Assert.Equal(s_initialOrdered, oldOrderedKeys);
        Assert.NotEqual(oldKd.Generation, renewedKd.Generation);
        Assert.NotEqual(oldOrdered.Generation, renewedOrdered.Generation);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>A deterministic search-work failure cannot remove or replace either current publication.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RefreshAsync_BudgetFailure_PreservesBothPublications(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var constrained = fixture.Graph.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        // Act
        var kdFailure = await Record.ExceptionAsync(() => constrained
            .KdIndex("spatial")
            .RefreshAsync(cancellationToken));

        var orderedFailure = await Record.ExceptionAsync(() => constrained
            .OrderedIndex<long>("ordered")
            .RefreshAsync(cancellationToken));

        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(currentKd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(currentOrdered, cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(kdFailure);
        Assert.IsType<GraphBudgetExceededException>(orderedFailure);
        Assert.Equal(initialKd.Generation, currentKd.Generation);
        Assert.Equal(initialOrdered.Generation, currentOrdered.Generation);
        Assert.Equal(s_initialKd, kdKeys);
        Assert.Equal(s_initialOrdered, orderedKeys);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Cancels actual source commands without clocks or weakened cancellation assertions.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RefreshAsync_SourceCancellation_PreservesBothPublications(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        using var kdCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var orderedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        fixture.Cancellation.NextCapture = kdCancellation;
        var kdFailure = await Record.ExceptionAsync(() => fixture.Kd.RefreshAsync(kdCancellation.Token));
        fixture.Cancellation.NextCapture = orderedCancellation;
        var orderedFailure = await Record.ExceptionAsync(() => fixture.Ordered.RefreshAsync(orderedCancellation.Token));
        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(currentKd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(currentOrdered, cancellationToken);

        // Assert
        Assert.True(kdCancellation.IsCancellationRequested);
        Assert.True(orderedCancellation.IsCancellationRequested);
        Assert.Null(fixture.Cancellation.NextCapture);
        Assert.IsType<OperationCanceledException>(kdFailure, exactMatch: false);
        Assert.IsType<OperationCanceledException>(orderedFailure, exactMatch: false);
        Assert.Equal(initialKd.Generation, currentKd.Generation);
        Assert.Equal(initialOrdered.Generation, currentOrdered.Generation);
        Assert.Equal(s_initialKd, kdKeys);
        Assert.Equal(s_initialOrdered, orderedKeys);
    }

    /// <summary>Rewinds persisted generations or process freshness tokens with a Host savepoint rollback.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ChangeAsync_HostSavepointRollback_RestoresBothCurrentViews(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var initialKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var initialOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        await fixture.Transaction.CreateSavepointAsync("host_change", cancellationToken);

        // Act
        await fixture.ChangeAsync(cancellationToken);
        using var duringKdSnapshot = await fixture.Kd.OpenAsync(cancellationToken);
        using var duringOrderedSnapshot = await fixture.Ordered.OpenAsync(cancellationToken);
        var duringKd = await KdKeysAsync(duringKdSnapshot, cancellationToken);
        var duringOrdered = await OrderedKeysAsync(duringOrderedSnapshot, cancellationToken);

        await fixture.Transaction.RollbackToSavepointAsync("host_change", cancellationToken);
        fixture.Context.ChangeTracker.Clear();
        using var restoredKdSnapshot = await fixture.Kd.OpenAsync(cancellationToken);
        using var restoredOrderedSnapshot = await fixture.Ordered.OpenAsync(cancellationToken);
        var restoredKd = await KdKeysAsync(restoredKdSnapshot, cancellationToken);
        var restoredOrdered = await OrderedKeysAsync(restoredOrderedSnapshot, cancellationToken);

        var capturedKd = await KdKeysAsync(initialKd, cancellationToken);
        var capturedOrdered = await OrderedKeysAsync(initialOrdered, cancellationToken);

        // Assert
        Assert.Equal(
            synchronous
                ? s_changedKd
                : s_initialKd,
            duringKd);

        Assert.Equal(
            synchronous
                ? s_changedOrdered
                : s_initialOrdered,
            duringOrdered);

        Assert.Equal(s_initialKd, restoredKd);
        Assert.Equal(s_initialOrdered, restoredOrdered);
        Assert.Equal(s_initialKd, capturedKd);
        Assert.Equal(s_initialOrdered, capturedOrdered);
    }

    /// <summary>Ends only optional index publications and leaves all business nodes intact.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DropAsync_Drop_LeavesHostNodesAndEndsBothPublications(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var kd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var ordered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // WHY: Release both setup readers before dropping publications and checking inactive fresh opens.
        // ReSharper disable once DisposeOnUsingVariable
        kd.Dispose();

        // WHY: The ordered reader is released before publications are dropped and fresh opens are checked.
        // ReSharper disable once DisposeOnUsingVariable
        ordered.Dispose();

        // Act
        await fixture.Kd.DropAsync(cancellationToken);
        await fixture.Ordered.DropAsync(cancellationToken);
        var kdFailure = await Record.ExceptionAsync(() => fixture.Kd.OpenAsync(cancellationToken));
        var orderedFailure = await Record.ExceptionAsync(() => fixture.Ordered.OpenAsync(cancellationToken));
        var rows = await fixture
            .Context
            .Set<Node>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(kdFailure)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(orderedFailure)
                .Reason);

        Assert.Equal(3, rows);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Retires only explicit nonactive persisted generations, preserving process snapshot ownership.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RetireAsync_Retirement_RequiresNonactivePersistedGeneration(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);
        using var previous = await fixture.Kd.RefreshAsync(cancellationToken);
        using var current = await fixture.Kd.RefreshAsync(cancellationToken);

        // WHY: Release generation readers before checking active-generation refusal and explicit retirement
        // semantics.
        // ReSharper disable once DisposeOnUsingVariable
        previous.Dispose();

        // WHY: The current reader is released before active-generation refusal and retirement are checked.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // Act
        var activeFailure = await Record.ExceptionAsync(() => fixture.Kd.RetireAsync(
            current.Generation,
            cancellationToken));

        var previousFailure = await Record.ExceptionAsync(() => fixture.Kd.RetireAsync(
            previous.Generation,
            cancellationToken));

        using var active = await fixture.Kd.OpenAsync(cancellationToken);
        var keys = await KdKeysAsync(active, cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(activeFailure);

        if (database)
        {
            Assert.Null(previousFailure);
        }
        else
        {
            Assert.IsType<GraphQueryException>(previousFailure);
        }

        Assert.Equal(current.Generation, active.Generation);
        Assert.Equal(s_initialKd, keys);
    }

    /// <summary>Requires explicit first activation and supports publishing genuinely empty populations.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OpenAsync_Empty_CaptureRequiresExplicitInitialization(
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, synchronous, cancellationToken);

        // Act
        var kdFailure = await Record.ExceptionAsync(() => fixture.Kd.OpenAsync(cancellationToken));
        var orderedFailure = await Record.ExceptionAsync(() => fixture.Ordered.OpenAsync(cancellationToken));
        var nodes = await fixture
            .Context
            .Set<Node>()
            .ToArrayAsync(cancellationToken);

        // WHY: Mutate the captured Host rows in place without a secondary enumeration or input buffer.
        foreach (var node in nodes.AsSpan())
        {
            node.Active = false;
        }

        await fixture.Context.SaveChangesAsync(cancellationToken);
        using var kd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var ordered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(kd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered, cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(kdFailure);
        Assert.IsType<GraphQueryException>(orderedFailure);
        Assert.Equal(0, kd.Count);
        Assert.Equal(0, ordered.Count);
        Assert.Empty(kdKeys);
        Assert.Empty(orderedKeys);
    }

    private static async Task<long[]> KdKeysAsync(
        GraphKdIndexSnapshot<int, long> snapshot,
        CancellationToken cancellationToken
    )
    {
        List<long> keys = [];

        await foreach (var match in snapshot
            .Nearest(s_origin, 10)
            .ReadAsync(cancellationToken)

            // WHY: The public iterator shares this factory/demand token without allocating a linked token source.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(match.Node.Key);
        }

        return [.. keys];
    }

    private static async Task<long[]> OrderedKeysAsync(
        GraphOrderedIndexSnapshot<int, long, long> snapshot,
        CancellationToken cancellationToken
    )
    {
        List<long> keys = [];

        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)

            // WHY: The public iterator shares this factory/demand token without allocating a linked token source.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(entry.Reference.Key);
        }

        return [.. keys];
    }
}
