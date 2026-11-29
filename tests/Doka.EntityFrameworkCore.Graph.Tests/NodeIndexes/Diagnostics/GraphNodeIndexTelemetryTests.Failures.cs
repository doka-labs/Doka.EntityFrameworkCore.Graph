namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexTelemetryTests
{
    /// <summary>Every terminal observes pre-cancellation without opening its deferred source.</summary>
    /// <param name="terminal">The selected terminal.</param>
    [Theory]
    [InlineData("read")]
    [InlineData("count")]
    [InlineData("page")]
    public async Task DrainAsync_AlreadyCancelledTerminal_DoesNotOpenSource(
        string terminal
    )
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var cancellation = new CancellationTokenSource();

        // WHY: This is the already-canceled input case; complete callbacks before invoking the terminal.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var source = new Source();
        var query = source.Query();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            switch (terminal)
            {
                case "read":
                    await DrainAsync(query, cancellation.Token);

                    break;
                case "count":
                    await query.CountAsync(cancellation.Token);

                    break;
                case "page":
                    await query.ToPageAsync(new GraphPageRequest.Offset(0, 0), cancellation.Token);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(terminal));
            }
        });

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Empty(source.Executions);
        Assert.Equal(0, source.Disposals);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index." + terminal, activity.OperationName);
        Assert.Equal("cancelled", activity.GetTagItem("graph.outcome"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertReleasedOwnership(listener);
        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>A summary-budget failure releases captured projection rows by their exact role.</summary>
    [Fact]
    public async Task ToPageAsync_PageSummaryBudgetFailure_ReleasesCapturedRows()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var source = new Source();
        var query = source.Query(new GraphQueryOptions { MaxRetainedSearchStates = 3 });

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 2, true),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(
            "budget_exceeded",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        AssertReleasedOwnership(listener);
    }

    /// <summary>Cancellation after one captured page row releases both native-source and page-owned roles.</summary>
    [Fact]
    public async Task ToPageAsync_PageCancellation_ReleasesCapturedRows()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var cancellation = new CancellationTokenSource();
        var source = new Source { CancelAfterFirst = cancellation };

        // Act
        var failure = await Record.ExceptionAsync(() => source
            .Query()
            .ToPageAsync(
                new GraphPageRequest.Offset(0, 2, true),
                cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(
            "cancelled",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        AssertReleasedOwnership(listener);
    }

    /// <summary>Source and cleanup failure identities survive all terminal wrappers and remain private.</summary>
    /// <param name="terminal">The selected terminal.</param>
    [Theory]
    [InlineData("read")]
    [InlineData("count")]
    [InlineData("page")]
    public async Task DrainAsync_SourceFailureAndCleanup_AreObservedAfterBothComplete(
        string terminal
    )
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var source = new FaultyRows(failMove: true);
        var query = new GraphNodeIndexQuery<int>(
            "private-index-key",
            new GraphQueryOptions(),
            static () => { },
            (_, _) => source);

        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            switch (terminal)
            {
                case "read":
                    await DrainAsync(query, cancellationToken);

                    break;
                case "count":
                    await query.CountAsync(cancellationToken);

                    break;
                case "page":
                    await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(terminal));
            }
        });

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Collection(
            aggregate.InnerExceptions,
            primary => Assert.Same(source.Primary, primary),
            cleanup => Assert.Same(source.Cleanup, cleanup));

        Assert.Equal(1, source.Disposals);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index." + terminal, activity.OperationName);
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Null(activity.StatusDescription);
        Assert.Empty(activity.Events);
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>A page's retained-row failure remains primary when iterator disposal also fails.</summary>
    [Fact]
    public async Task ToPageAsync_PageConsumerBudgetFailure_SurvivesCursorCleanup()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var source = new FaultyRows(failMove: false);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 0 };
        var query = new GraphNodeIndexQuery<int>("private-index-key", options, static () => { }, (_, _) => source);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 1),
            TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Collection(
            aggregate.InnerExceptions,
            primary => Assert.IsType<GraphBudgetExceededException>(primary),
            cleanup => Assert.Same(source.Cleanup, cleanup));

        Assert.Equal(1, source.Disposals);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index.page", activity.OperationName);
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertPrivateTagsAbsent(listener);
    }

    private sealed class FaultyRows : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private readonly bool _failMove;
        private int _position;

        internal FaultyRows(
            bool failMove
        )
        {
            _failMove = failMove;
        }

        internal Exception Primary { get; } = new InvalidOperationException("private-original-payload");
        internal Exception Cleanup { get; } = new IOException("private-cleanup-payload");
        internal int Disposals { get; private set; }

        public IAsyncEnumerator<int> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => this;

        public int Current => _position;

        public ValueTask<bool> MoveNextAsync()
        {
            _position++;

            return _failMove
                ? ValueTask.FromException<bool>(Primary)
                : ValueTask.FromResult(_position <= 2);
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;

            return ValueTask.FromException(Cleanup);
        }
    }
}
