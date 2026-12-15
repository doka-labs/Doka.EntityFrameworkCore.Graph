namespace Doka.Graph.Tests;

/// <summary>Distinguishes an enumerator's captured demand from its uncanceled shared operation scope.</summary>
public sealed class GraphCapturedDemandCancellationTests
{
    private static readonly int[] s_nodes = [0, 1, 2];
    private static readonly TestEdge<int>[] s_edges = [new(1, 0, 1), new(2, 0, 2)];

    /// <summary>A canceled captured demand cannot publish either a seed or an already buffered next row.</summary>
    /// <param name="buffered">Whether one row has already been emitted from a two-row native batch.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoveNextAsync_CapturedDemandCancellation_StopsSeedAndBufferedPublication(
        bool buffered
    )
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            TestContext.Current.CancellationToken);

        var source = new GraphReadSourceFixture<int>(s_nodes, s_edges);
        var search = new BreadthFirstSearch<string, int, int>(
            source,
            execution,
            0,
            GraphTraversalDirection.Forward,
            false,
            false,
            false,
            true,
            demand.Token);

        if (buffered)
        {
            await search.MoveNextAsync();
            await search.MoveNextAsync();
        }

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        demand.Cancel();
        var reads = source.ReadCalls;

        // Act
        var failure = await Record.ExceptionAsync(async () => await search.MoveNextAsync());
        await search.DisposeAsync();

        // Assert
        var cancellation = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(demand.Token, cancellation.CancellationToken);
        Assert.Equal(reads, source.ReadCalls);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(execution.CancellationToken.IsCancellationRequested);
    }

    /// <summary>Bidirectional expansion consumes its explicit demand independently of the operation scope.</summary>
    /// <param name="duringRead">Whether cancellation occurs inside the first source read.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_BidirectionalDemand_StopsBeforeOrDuringSourceIoAndClosesOwners(
        bool duringRead
    )
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            TestContext.Current.CancellationToken);

        var observedCancellationToken = CancellationToken.None;
        var source = new GraphReadSourceFixture<int>(s_nodes, s_edges)
        {
            ReadPause = duringRead
                ? cancellationToken =>
                {
                    observedCancellationToken = cancellationToken;

                    // WHY: The awaited search completes this read-pause callback before the demand cancellation source
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    demand.Cancel();

                    return ValueTask.CompletedTask;
                }
                : null,
        };

        var search = new GraphBidirectionalSearch<string, int, int>(source, execution, true);

        if (!duringRead)
        {
            // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read
            // and its ownership state.
            // ReSharper disable once MethodHasAsyncOverload
            demand.Cancel();
        }

        // Act
        var failure = await Record.ExceptionAsync(async () => await search.RunAsync(
            0,
            2,
            GraphTraversalDirection.Forward,
            demand.Token));

        // Assert
        var cancellation = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(demand.Token, cancellation.CancellationToken);
        Assert.Equal(
            duringRead
                ? demand.Token
                : CancellationToken.None,
            observedCancellationToken);

        Assert.Equal(
            duringRead
                ? 1
                : 0,
            source.OpenCalls);

        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(execution.CancellationToken.IsCancellationRequested);
    }

    /// <summary>Canceled initial agenda adoption still releases the newly created work and its parent alias.</summary>
    [Fact]
    public async Task RunAsync_JourneyDemandCancellation_RejectsSeedPublicationWithoutLeakingWork()
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            TestContext.Current.CancellationToken);

        var start = GraphJourneyReadSourceFixture<string>.Node("S");
        var target = GraphJourneyReadSourceFixture<string>.Node("T");
        var source = new GraphJourneyReadSourceFixture<string>([start, target], []);
        var request = new GraphJourneyRequest(
            new DateTime(0, DateTimeKind.Utc),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = new GraphJourneyDiagnostics();
        var search = new GraphJourneySearch<string, string, int>(
            source,
            "T",
            request,
            GraphTraversalDirection.Forward,
            execution,
            GraphJourneyReduction.None,
            diagnostics);

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        demand.Cancel();

        // Act
        var failure = await Record.ExceptionAsync(async () => await search.RunAsync(start, null, demand.Token));
        await search.DisposeAsync();

        // Assert
        var cancellation = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(demand.Token, cancellation.CancellationToken);
        Assert.Equal(0, diagnostics.Seeds);
        Assert.Equal(0, source.JourneyOpenCalls);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(search.CleanupFailed);
    }
}
