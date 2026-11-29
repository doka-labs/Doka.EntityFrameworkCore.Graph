namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexTests
{
    /// <summary>Public node creation supplies index values independently of tracked Host entities.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EnsureAsync_DirectNodeCreation_MaintainsOnlySynchronousViews(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var previousKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var previousOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        var added = await fixture
            .Graph
            .Mutations()
            .Node(6)
            .WithData(s_values)
            .EnsureAsync(new Values(1, 1, 5, 1, true), cancellationToken);

        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(kd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered.Enumerate(false), cancellationToken);
        var persisted = await fixture
            .Context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(
                row => row.GraphId == 1 && row.Id == 6,
                cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(
            synchronous
                ?
                [
                    1,
                    6,
                    2,
                    3,
                    5,
                ]
                : s_initial,
            kdKeys);

        Assert.Equal(
            synchronous
                ?
                [
                    1,
                    6,
                    2,
                    3,
                    5,
                ]
                : s_initial,
            orderedKeys);

        Assert.Equal(1, persisted.X);
        Assert.Equal(5, persisted.Rank);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Removing a business node retains references in an already captured older generation.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RemoveAsync_DirectNodeRemoval_MaintainsCurrentViewsAndRetainsOldCapturedReferences(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var previousKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var previousOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        var removed = await fixture
            .Graph
            .Mutations()
            .Node(1)
            .RemoveAsync(cancellationToken);

        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(kd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered.Enumerate(false), cancellationToken);
        var previousKeys = await KdKeysAsync(previousKd.Nearest(new double[] { 0, 0 }, 20), cancellationToken);
        var stillExists = await fixture
            .Context
            .Set<Node>()
            .AnyAsync(
                row => row.GraphId == 1 && row.Id == 1,
                cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(
            synchronous
                ? [2, 3, 5]
                : s_initial,
            kdKeys);

        Assert.Equal(
            synchronous
                ? [2, 3, 5]
                : s_initial,
            orderedKeys);

        Assert.Equal(s_initial, previousKeys);
        Assert.False(stillExists);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Current Host projection identifies removed references without inventing historical entities.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Remove_CurrentHostResolution_PreservesCapturedValuesAndMarksMissingReferences(
        string target,
        bool database,
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await CreateAsync(target, database, synchronous, cancellationToken);
        using var previousKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var previousOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var rows = await fixture
            .Context
            .Set<Node>()
            .Where(row => row.GraphId == 1)
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        // Act
        fixture.Context.Remove(rows[0]);
        rows[1].Rank = null;
        rows[2].Rank = 77;
        await fixture.Context.SaveChangesAsync(cancellationToken);
        fixture.Context.ChangeTracker.Clear();
        var kdQuery = previousKd
            .Nearest(new double[] { 0, 0 }, 20)
            .ResolveCurrent<Node, long?>(row => row.Rank);

        var orderedQuery = previousOrdered
            .Enumerate(false)
            .ResolveCurrent<Node>();

        var kd = new List<GraphNodeIndexResolution<GraphKdMatch<int, long>, long?>>();
        var ordered = new List<GraphNodeIndexResolution<GraphOrderedEntry<int, long, SortKey>, Node>>();

        // WHY: ReadAsync already receives this token; retain explicit demand cancellation without a linked token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in kdQuery
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            kd.Add(row);
        }

        // WHY: ReadAsync already receives this token; retain explicit demand cancellation without a linked token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in orderedQuery
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            ordered.Add(row);
        }

        // Assert
        Assert.Equal(s_initial, kd.Select(row => row.IndexValue.Node.Key));
        Assert.False(kd[0].Current.IsSpecified);
        Assert.True(kd[1].Current.IsSpecified);
        Assert.Null(kd[1].Current.Value);
        Assert.Equal(77, kd[2].Current.Value);
        Assert.Equal(s_initial, ordered.Select(row => row.IndexValue.Reference.Key));
        Assert.False(ordered[0].Current.IsSpecified);
        Assert.Equal(10, ordered[2].IndexValue.SortKey.Rank);
        Assert.Equal(77, ordered[2].Current.Value.Rank);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }
}
