namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies index page semantics against an independently ordered finite source.</summary>
public sealed class GraphNodeIndexQueryTests
{
    /// <summary>Counting must preserve the first offset page rather than replace it with the final suffix.</summary>
    [Fact]
    public async Task ToPageAsync_OffsetWithCount_PreservesRequestedPage()
    {
        // Arrange
        var query = Create(new GraphQueryOptions { MaxExaminedTransitions = 8 });

        // Act
        var page = await query.ToPageAsync(
            new GraphPageRequest.Offset(2, 2, true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2, 3], page.Items);
        Assert.Equal(8L, page.TotalCount);
        Assert.Equal(2L, page.Before!.Values[0]);
        Assert.Equal(3L, page.After!.Values[0]);
    }

    /// <summary>A backward start selects the last bounded suffix in presentation order.</summary>
    [Fact]
    public async Task ToPageAsync_BackwardStart_KeepsOnlyLastRequestedRows()
    {
        // Arrange
        var query = Create(new GraphQueryOptions { MaxRetainedSearchStates = 6 });

        // Act
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(null, SeekDirection.Backward, 3, true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([5, 6, 7], page.Items);
        Assert.Equal(8L, page.TotalCount);
    }

    /// <summary>Seek uses captured position values without resolving an anchor entity.</summary>
    [Theory]
    [InlineData(SeekDirection.Forward, 3L, 4, 5)]
    [InlineData(SeekDirection.Backward, 4L, 2, 3)]
    public async Task ToPageAsync_Seek_RespectsExclusiveBoundary(
        SeekDirection direction,
        long boundary,
        int first,
        int second
    )
    {
        // Arrange
        var query = Create(new GraphQueryOptions());
        var position = query.ImportPosition(new GraphPagePosition("fixed-query", [boundary]).Export());

        // Act
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, direction, 2),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([first, second], page.Items);
        Assert.Null(page.TotalCount);
    }

    /// <summary>A zero-sized page still obtains its explicitly requested complete count.</summary>
    [Fact]
    public async Task ToPageAsync_EmptyPage_CanRequestCompleteCount()
    {
        // Arrange
        var query = Create(new GraphQueryOptions());

        // Act
        var page = await query.ToPageAsync(
            new GraphPageRequest.Offset(100, 0, true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(8L, page.TotalCount);
        Assert.Null(page.Before);
        Assert.Null(page.After);
    }

    /// <summary>Foreign generation/query positions are rejected before any population execution.</summary>
    [Fact]
    public void ImportPosition_Position_RequiresExactQueryBinding()
    {
        // Arrange
        var query = Create(new GraphQueryOptions());
        var bytes = new GraphPagePosition("other-generation", [0L]).Export();

        // Act
        var exception = Record.Exception(() => query.ImportPosition(bytes));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(exception)
                .Reason);
    }

    /// <summary>Cancellation remains observable even when no page rows are requested.</summary>
    [Fact]
    public async Task ToPageAsync_AlreadyCanceled_EmptyPageDoesNotSucceed()
    {
        // Arrange
        var query = Create(new GraphQueryOptions());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var exception = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 0),
            cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(exception);
    }

    private static GraphNodeIndexQuery<int> Create(
        GraphQueryOptions options
    ) => new("fixed-query", options, static () => { }, Values);

    private static async IAsyncEnumerable<int> Values(
        GraphExecutionScope execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // WHY: Exercise a genuinely deferred asynchronous source without wall-clock assumptions.
        await Task.Yield();

        for (var index = 0; index < 8; index++)
        {
            execution.Checkpoint(cancellationToken);
            execution.AcquireTransition();
            yield return index;
        }
    }
}
