namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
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
}
