namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks bounded index observations at the actual terminal and cleanup boundaries.</summary>
[Collection(GraphTelemetryIsolation.Name)]
public sealed partial class GraphNodeIndexTelemetryTests
{
    /// <summary>Disabled no-result diagnostics preserves the original Task and cancellation token.</summary>
    [Fact]
    public void RunAsync_DisabledNoResultDispatch_PreservesOriginalTask()
    {
        // Arrange
        var task = Task.CompletedTask;
        var receiver = new TokenReceiver();
        var before = Activity.Current;
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var result = GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.IndexDrop,
            "private-provider-payload",
            (Task: task, Receiver: receiver),
            static (state, operationCancellationToken) =>
            {
                state.Receiver.Value = operationCancellationToken;

                return state.Task;
            },
            cancellationToken);

        // Assert
        Assert.Same(task, result);
        Assert.Equal(cancellationToken, receiver.Value);
        Assert.Same(before, Activity.Current);
    }

    /// <summary>Disabled index streaming installs no optional numeric observation ledger.</summary>
    [Fact]
    public async Task DrainAsync_DisabledStream_HasNoObservationLedger()
    {
        // Arrange
        var source = new Source();
        var query = source.Query();
        var before = Activity.Current;

        // Act
        var count = await DrainAsync(query, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4L, count);
        Assert.Null(
            Assert.Single(source.Executions)
                .Observations);

        Assert.Equal(1, source.Disposals);
        Assert.Same(before, Activity.Current);
    }

    /// <summary>Trace-only listeners do not activate numeric collection.</summary>
    [Fact]
    public async Task DrainAsync_TraceOnlyStream_KeepsNumericCollectionDisabled()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(metrics: false);
        var source = new Source();

        // Act
        var count = await DrainAsync(source.Query(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4L, count);
        Assert.Null(
            Assert.Single(source.Executions)
                .Observations);

        Assert.Equal(
            "graph.index.read",
            Assert.Single(listener.Activities)
                .OperationName);

        Assert.Empty(listener.Measurements);
    }

    /// <summary>Metrics-only listeners observe the index terminal without requiring an Activity.</summary>
    [Fact]
    public async Task DrainAsync_MetricsOnlyStream_HasOneNumericOwner()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(sampled: false);
        var source = new Source();

        // Act
        var count = await DrainAsync(source.Query(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4L, count);
        Assert.NotNull(
            Assert.Single(source.Executions)
                .Observations);

        Assert.Empty(listener.Activities);
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
    }

    /// <summary>Stream, exact count, and page-with-count each publish one logical observation.</summary>
    /// <param name="terminal">The explicit terminal to execute.</param>
    [Theory]
    [InlineData("read")]
    [InlineData("count")]
    [InlineData("page")]
    public async Task DrainAsync_Terminal_HasOneObservationAndNoPrivateTags(
        string terminal
    )
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var source = new Source();
        var query = source.Query();
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var count = terminal switch
        {
            "read" => await DrainAsync(query, cancellationToken),
            "count" => await query.CountAsync(cancellationToken),
            "page" => (await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken))
                .TotalCount.GetValueOrDefault(),
            _ => throw new ArgumentOutOfRangeException(nameof(terminal)),
        };

        // Assert
        Assert.Equal(4L, count);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index." + terminal, activity.OperationName);
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
        Assert.Equal("unspecified", activity.GetTagItem("graph.provider"));
        Assert.Equal(ActivityStatusCode.Ok, activity.Status);
        Assert.Equal(1, source.Disposals);
        Assert.Single(source.Executions);
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        Assert.Contains(listener.Measurements, item => item is { Name: "doka.graph.execution.work", Value: > 0 });
        Assert.Contains(
            listener.Measurements,
            item => item is { Name: "doka.graph.execution.ownership", Value: 0 }
                && item.Tags.Any(tag => tag is { Key: "graph.measure", Value: "retained" }));

        AssertReleasedOwnership(listener);
        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>A paused consumer's early disposal closes its single logical lifetime after cursor cleanup.</summary>
    [Fact]
    public async Task GetAsyncEnumerator_EarlyDisposal_IsObservedOnlyAfterFirstDemand()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var source = new Source();
        var stream = source
            .Query()
            .ReadAsync(TestContext.Current.CancellationToken);

        // Act
        var beforeDemand = listener.Activities.Count;
        var reader = stream.GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var moved = await reader.MoveNextAsync();
        await reader.DisposeAsync();

        // Assert
        Assert.Equal(0, beforeDemand);
        Assert.True(moved);
        Assert.Equal(1, source.Disposals);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index.read", activity.OperationName);
        Assert.Equal("disposed", activity.GetTagItem("graph.outcome"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertReleasedOwnership(listener);
    }

    /// <summary>Cancellation between demands drains cleanup without replacing the operation token.</summary>
    [Fact]
    public async Task MoveNextAsync_CancellationAfter_YieldIsObservedAfterCleanup()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var cancellation = new CancellationTokenSource();
        var source = new Source();
        var reader = source
            .Query()
            .ReadAsync(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        var moved = await reader.MoveNextAsync();

        // WHY: Complete cancellation callbacks synchronously before requesting the next cursor value.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var failure = await Record.ExceptionAsync(async () => await reader.MoveNextAsync());
        await reader.DisposeAsync();

        // Assert
        Assert.True(moved);
        var cancelled = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(cancellation.Token, cancelled.CancellationToken);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(
            "cancelled",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertReleasedOwnership(listener);
        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>The no-result adapter retains an exact failure object and exports no exception payload.</summary>
    [Fact]
    public async Task RunAsync_NoResultFailure_IsObservedWithoutPayloadOrWrapping()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var primary = new InvalidOperationException("private-password-connection-and-index-name");

        // Act
        var failure = await Record.ExceptionAsync(() => GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.IndexRetire,
            "private-provider-name",
            primary,
            static (error, _) => Task.FromException(error),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, failure);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index.retire", activity.OperationName);
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Null(activity.StatusDescription);
        Assert.Empty(activity.Events);
        AssertPrivateTagsAbsent(listener);
    }

    private static async Task<long> DrainAsync(
        GraphNodeIndexQuery<int> query,
        CancellationToken cancellationToken
    )
    {
        long count = 0;
        await using var reader = query
            .ReadAsync(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (await reader
            .MoveNextAsync()
            .ConfigureAwait(false))
        {
            count++;
        }

        return count;
    }

    private static void AssertPrivateTagsAbsent(
        GraphTelemetryProbe listener
    )
    {
        Assert.DoesNotContain(
            "private-",
            string.Join(
                " ",
                listener
                    .Activities
                    .SelectMany(activity => activity.TagObjects)
                    .Select(tag => tag.Value)));

        Assert.DoesNotContain(
            "private-",
            string.Join(
                " ",
                listener
                    .Measurements
                    .SelectMany(item => item.Tags)
                    .Select(tag => tag.Value)));

        Assert.DoesNotContain(
            listener.Measurements.SelectMany(item => item.Tags),
            tag =>
                tag.Key is "graph.index"
                    or "graph.index_name"
                    or "graph.dimension"
                    or "graph.key"
                    or "graph.coordinates");
    }

    private static void AssertReleasedOwnership(
        GraphTelemetryProbe listener
    )
    {
        Assert.All(
            listener
                .Measurements
                .SelectMany(item => item.Tags)
                .Where(tag => tag.Key is "graph.ledger"),
            tag => Assert.Equal("valid", tag.Value));

        Assert.All(
            listener.Measurements.Where(item => item is { Name: "doka.graph.execution.ownership" }
                && item.Tags.Any(tag => tag is { Key: "graph.measure", Value: "retained" })),
            item => Assert.Equal(0d, item.Value));
    }

    private sealed class TokenReceiver
    {
        internal CancellationToken Value { get; set; }
    }

    private sealed class Source
    {
        internal List<GraphExecutionScope> Executions { get; } = [];
        internal int Disposals { get; private set; }
        internal CancellationTokenSource? CancelAfterFirst { get; init; }

        internal GraphNodeIndexQuery<int> Query(
            GraphQueryOptions? options = null
        ) => new(
            "private-index-dimension-key-password",
            options ?? new GraphQueryOptions(),
            static () => { },
            ReadAsync);

        private async IAsyncEnumerable<int> ReadAsync(
            GraphExecutionScope execution,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            Executions.Add(execution);

            // WHY: Resume across a real asynchronous boundary without a wall-clock dependency.
            await Task.Yield();
            execution.Retain(1, GraphRetainedRole.SourceCursor);

            try
            {
                for (var value = 0; value < 4; value++)
                {
                    if (value is 1)
                    {
                        // WHY: Finish callbacks before this exact source checkpoint, rather than scheduling them later.
                        // ReSharper disable once MethodHasAsyncOverload
                        CancelAfterFirst?.Cancel();
                    }

                    execution.Checkpoint(cancellationToken);
                    execution.AcquireTransition();

                    yield return value;
                }
            }
            finally
            {
                execution.Release(1, GraphRetainedRole.SourceCursor);
                Disposals++;
            }
        }
    }
}
