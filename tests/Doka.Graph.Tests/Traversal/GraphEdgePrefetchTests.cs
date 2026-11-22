namespace Doka.Graph.Tests;

/// <summary>Checks deferred examination, future-source bounds and failure-safe prefetch ownership.</summary>
public sealed class GraphEdgePrefetchTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly string[] s_futureCandidates = ["B", "b", "C", "D"];
    private static readonly string[] s_singleFutureCandidate = ["B"];

    /// <summary>Reading ahead preserves the future source's unexamined work until ordinary demand.</summary>
    [Fact]
    public async Task PrepareAsync_RawFutureSources_DoNotChargeTransitionsOrValidateUnusedEdgeFacts()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 10,
                MaxRetainedSearchStates = 100,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, StringComparer.OrdinalIgnoreCase);
        var created = new List<RawCursor>();

        ValueTask<IGraphPrefetchEdgeCursor<string, int>> Create(
            string node,
            CancellationToken factoryCancellationToken
        )
        {
            execution.Checkpoint(factoryCancellationToken);
            var cursor = new RawCursor(execution);
            created.Add(cursor);

            return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
        }

        // Act
        await cache.PrepareAsync(
            s_futureCandidates,
            GraphTraversalDirection.Forward,
            2,
            Create,
            TestContext.Current.CancellationToken);

        var examinedBeforeDemand = execution.ExaminedTransitions;
        var demanded = cache.Take("b", GraphTraversalDirection.Forward);
        var examinedAfterTransfer = execution.ExaminedTransitions;
        await demanded!.DisposeAsync();
        await cache.DisposeAsync();

        // Assert
        Assert.Equal(2, created.Count);
        Assert.All(created, cursor => Assert.Equal(1, cursor.Prepared));
        Assert.All(created, cursor => Assert.Equal(0, cursor.Reads));
        Assert.All(created, cursor => Assert.True(cursor.Disposed));
        Assert.Equal(0L, examinedBeforeDemand);
        Assert.Equal(0L, examinedAfterTransfer);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Cancellation after factory acquisition closes the returned cursor before any preparation.</summary>
    [Fact]
    public async Task PrepareAsync_FactoryDemandFlowsAndCanceledAcquisition_ReleasesItsOwner()
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            TestContext.Current.CancellationToken);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, StringComparer.Ordinal);
        var cursor = new RawCursor(execution);
        var observedCancellationToken = CancellationToken.None;

        // Act
        var failure = await Record.ExceptionAsync(async () => await cache.PrepareAsync(
            s_singleFutureCandidate,
            GraphTraversalDirection.Forward,
            1,
            (_, factoryCancellationToken) =>
            {
                observedCancellationToken = factoryCancellationToken;
                demand.Cancel();

                return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
            },
            demand.Token));

        await cache.DisposeAsync();

        // Assert
        var cancellation = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(demand.Token, observedCancellationToken);
        Assert.Equal(demand.Token, cancellation.CancellationToken);
        Assert.True(cursor.Disposed);
        Assert.Equal(0, cursor.Prepared);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>A canceled future-source read releases every owned cursor and preserves the token failure.</summary>
    [Fact]
    public async Task PrepareAsync_CancellationDuringRawRead_ReleasesThePartiallyPreparedSource()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            cancellation.Token);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, StringComparer.Ordinal);
        var cursor = new RawCursor(execution) { BeforePrepare = cancellation.Cancel };

        // Act
        var failure = await Record.ExceptionAsync(async () => await cache.PrepareAsync(
            s_singleFutureCandidate,
            GraphTraversalDirection.Forward,
            1,
            (_, factoryCancellationToken) =>
            {
                execution.Checkpoint(factoryCancellationToken);

                return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
            },
            cancellation.Token));

        await cache.DisposeAsync();

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(cursor.Disposed);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Both preparation and cleanup errors survive a failed speculative native source.</summary>
    [Fact]
    public async Task PrepareAsync_PreparationAndIndependentCleanupFailures_AreBothReported()
    {
        // Arrange
        var primary = new InvalidOperationException("prepare");
        var cleanup = new InvalidOperationException("cleanup");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, StringComparer.Ordinal);
        var cursor = new RawCursor(execution)
        {
            PrepareFailure = primary,
            CleanupFailure = cleanup,
        };

        // Act
        var failure = await Record.ExceptionAsync(async () => await cache.PrepareAsync(
            s_singleFutureCandidate,
            GraphTraversalDirection.Forward,
            1,
            (_, factoryCancellationToken) =>
            {
                execution.Checkpoint(factoryCancellationToken);

                return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
            },
            TestContext.Current.CancellationToken));

        await cache.DisposeAsync();

        // Assert
        var aggregate = Assert
            .IsType<AggregateException>(failure)
            .Flatten();

        Assert.Contains(primary, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Failure rollback never calls a comparer whose behavior changed during native preparation.</summary>
    [Fact]
    public async Task PrepareAsync_FailedPreparation_PreservesOriginalAndCleanupWhenComparerNowThrows()
    {
        // Arrange
        var primary = new InvalidOperationException("native prepare");
        var cleanup = new InvalidOperationException("native cleanup");
        var comparer = new ThrowingComparer();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, comparer);
        var cursor = new RawCursor(execution)
        {
            BeforePrepare = () => comparer.Throw = true,
            PrepareFailure = primary,
            CleanupFailure = cleanup,
        };

        // Act
        var failure = await Record.ExceptionAsync(async () => await cache.PrepareAsync(
            s_singleFutureCandidate,
            GraphTraversalDirection.Forward,
            1,
            (_, factoryCancellationToken) =>
            {
                execution.Checkpoint(factoryCancellationToken);

                return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
            },
            TestContext.Current.CancellationToken));

        await cache.DisposeAsync();

        // Assert
        var errors = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, errors);
        Assert.Contains(cleanup, errors);
        Assert.DoesNotContain(comparer.Failure, errors);
        Assert.True(cursor.Disposed);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>A failed lookup leaves ownership available to comparer-independent final cleanup.</summary>
    [Fact]
    public async Task Take_LookupComparerFailure_DoesNotOrphanAPreparedNativeCursor()
    {
        // Arrange
        var comparer = new ThrowingComparer();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cache = new GraphEdgePrefetchCache<string, int>(execution, comparer);
        var cursor = new RawCursor(execution);
        await cache.PrepareAsync(
            s_singleFutureCandidate,
            GraphTraversalDirection.Forward,
            1,
            (_, factoryCancellationToken) =>
            {
                execution.Checkpoint(factoryCancellationToken);

                return ValueTask.FromResult<IGraphPrefetchEdgeCursor<string, int>>(cursor);
            },
            TestContext.Current.CancellationToken);

        comparer.Throw = true;

        // Act
        var failure = Record.Exception(() => cache.Take("B", GraphTraversalDirection.Forward));
        await cache.DisposeAsync();

        // Assert
        Assert.Same(comparer.Failure, failure);
        Assert.True(cursor.Disposed);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Explicit candidate choices survive resolution even without any artificial execution ceiling.</summary>
    [Fact]
    public void Resolve_ResolvingUnlimitedOptions_PreservesTheActualPerCallCandidate()
    {
        // Arrange
        var algorithms = new GraphAlgorithmOptions
        {
            DiscoveryRoundWorkset = true,
            PrefetchSourceCount = 2,
        };

        var options = new GraphQueryOptions { Algorithms = algorithms };

        // Act
        var resolved = GraphQueryOptions.Resolve(options);

        // Assert
        Assert.Same(algorithms, resolved.Algorithms);
        Assert.Null(resolved.MaxRetainedSearchStates);
        Assert.Null(resolved.MaxExaminedTransitions);
        Assert.Null(resolved.MaxElapsedTime);
    }

    private sealed class ThrowingComparer : IEqualityComparer<string>
    {
        internal bool Throw { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("native equality");

        public bool Equals(
            string? x,
            string? y
        ) => Throw
            ? throw Failure
            : StringComparer.Ordinal.Equals(x, y);

        public int GetHashCode(
            string value
        ) => Throw
            ? throw Failure
            : StringComparer.Ordinal.GetHashCode(value);
    }

    private sealed class RawCursor : IGraphPrefetchEdgeCursor<string, int>
    {
        private readonly GraphExecutionScope _execution;

        public RawCursor(
            GraphExecutionScope execution
        )
        {
            _execution = execution;
        }

        internal int Prepared { get; private set; }
        internal int Reads { get; private set; }
        internal bool Disposed { get; private set; }
        internal Action? BeforePrepare { get; init; }
        internal Exception? PrepareFailure { get; init; }
        internal Exception? CleanupFailure { get; init; }
        public int PreparedCapacity => 0;

        public ValueTask PrepareAsync(
            CancellationToken cancellationToken
        )
        {
            Prepared++;
            BeforePrepare?.Invoke();
            _execution.Checkpoint(cancellationToken);

            if (PrepareFailure is { } failure)
            {
                throw failure;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<GraphEdgeBatch<string, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            Reads++;
            _execution.AcquireTransition();

            throw new InvalidOperationException("Unused speculative edge facts must not be consumed.");
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            if (CleanupFailure is { } failure)
            {
                throw failure;
            }

            return ValueTask.CompletedTask;
        }
    }
}
