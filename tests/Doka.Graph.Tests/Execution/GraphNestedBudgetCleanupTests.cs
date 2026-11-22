namespace Doka.Graph.Tests;

/// <summary>Distinguishes nested cleanup failures from optional exploration stops in the same execution.</summary>
public sealed class GraphNestedBudgetCleanupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreReachabilityAsync_StructuralRead_PropagatesTheSameOwnedNestedCleanupFailure(
        bool asynchronous
    )
    {
        // Arrange
        const long retainedCap = 1000;
        var probe = new CleanupProbe(retainedCap + 1);
        GraphReadSourceFixture<int>? source = null;
        source = new GraphReadSourceFixture<int>([0, 1], [new TestEdge<int>(1, 0, 1)])
        {
            BeforeRead = () =>
            {
                probe.Bind(

                    // WHY: This deterministic probe intentionally observes live state changes during execution.
                    // ReSharper disable once AccessToModifiedClosure
                    source?.LastExecution
                    ?? throw new InvalidOperationException("The forward read has no actual execution."));

                if (!asynchronous)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(probe, null));
                }
            },
            ReadPause = asynchronous
                ? async cancellationToken =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(probe, null));
                }
                : null,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = retainedCap };
        GraphReachabilityExploration? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            result = await traversal.ExploreReachabilityAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);
        });

        // Assert
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        var cleanupFailure = Assert.IsType<GraphBudgetExceededException>(probe.Failure);
        Assert.True(execution.IsOwnedBudgetFailure(cleanupFailure));
        Assert.True(cleanupFailure.HasCleanupOrigin);
        Assert.False(execution.IsEligibleBudgetStop(cleanupFailure));
        Assert.Same(execution, cleanupFailure.ExecutionOwner);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, cleanupFailure.Budget);
        Assert.Equal(1, probe.DisposeCalls);
        Assert.Equal(1, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
        Assert.Same(cleanupFailure, error);
        Assert.Null(result);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExploreMinimumSignedCostAsync_WeightedRead_PropagatesTheSameOwnedNestedCleanupFailure(
        bool allowNegative,
        bool asynchronous
    )
    {
        // Arrange
        const long retainedCap = 1000;
        var probe = new CleanupProbe(retainedCap + 1);
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            BeforeRead = execution =>
            {
                probe.Bind(execution);

                if (!asynchronous)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(probe, null));
                }
            },
            ReadPause = asynchronous
                ? async cancellationToken =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(probe, null));
                }
                : null,
        };

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = retainedCap };
        object? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (allowNegative)
            {
                result = await traversal.ExploreMinimumSignedCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                result = await traversal.ExploreMinimumCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        var cleanupFailure = Assert.IsType<GraphBudgetExceededException>(probe.Failure);
        Assert.True(execution.IsOwnedBudgetFailure(cleanupFailure));
        Assert.True(cleanupFailure.HasCleanupOrigin);
        Assert.False(execution.IsEligibleBudgetStop(cleanupFailure));
        Assert.Same(execution, cleanupFailure.ExecutionOwner);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, cleanupFailure.Budget);
        Assert.Equal(1, probe.DisposeCalls);
        Assert.Equal(1, source.CostReadCalls);
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
        Assert.Same(cleanupFailure, error);
        Assert.Null(result);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void IsEligibleBudgetStop_Actual_ForwardBudgetFailureRemainsAnEligibleStop(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var captured = GraphExecutionScopeTests.CaptureActualBudgetFailure(dimension);

        // Act
        var eligible = captured.Execution.IsEligibleBudgetStop(captured.Failure);

        // Assert
        Assert.True(eligible);
        Assert.True(captured.Execution.IsOwnedBudgetFailure(captured.Failure));
        Assert.False(captured.Failure.HasCleanupOrigin);
        Assert.Equal(dimension, captured.Failure.Budget);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CaptureAsync_NullOrSuccessfulCleanup_DoesNotMarkThePrimaryForwardFailure(
        bool asynchronous,
        bool hasOwner
    )
    {
        // Arrange
        var captured = GraphExecutionScopeTests.CaptureActualBudgetFailure(GraphBudgetKind.RetainedSearchStates);
        var owner = hasOwner
            ? new SuccessfulCleanupProbe()
            : null;

        // Act
        var failure = asynchronous
            ? await GraphReadCleanup.CaptureAsync(owner, captured.Failure)
            : GraphReadCleanup.Capture(owner, captured.Failure);

        var eligible = captured.Execution.IsEligibleBudgetStop(captured.Failure);

        // Assert
        Assert.Same(captured.Failure, failure);
        Assert.True(eligible);
        Assert.True(captured.Execution.IsOwnedBudgetFailure(captured.Failure));
        Assert.False(captured.Failure.HasCleanupOrigin);
        Assert.Equal(
            hasOwner
                ? 1
                : 0,
            owner?.DisposeCalls ?? 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combine_GenericCombination_DoesNotAssignCleanupOrigin(
        bool hasPrimary
    )
    {
        // Arrange
        var captured = GraphExecutionScopeTests.CaptureActualBudgetFailure(GraphBudgetKind.RetainedSearchStates);
        var primary = hasPrimary
            ? new InvalidOperationException("An independent forward error.")
            : null;

        // Act
        var combined = GraphReadCleanup.Combine(primary, captured.Failure);
        var eligible = captured.Execution.IsEligibleBudgetStop(captured.Failure);

        // Assert
        Assert.True(eligible);
        Assert.True(captured.Execution.IsOwnedBudgetFailure(captured.Failure));
        Assert.False(captured.Failure.HasCleanupOrigin);

        if (hasPrimary)
        {
            Assert.Collection(
                Assert.IsType<AggregateException>(combined)
                    .InnerExceptions,
                error => Assert.Same(primary, error),
                error => Assert.Same(captured.Failure, error));
        }
        else
        {
            Assert.Same(captured.Failure, combined);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptureAsync_CleanupOrigin_StaysOnTheSameObjectAcrossLaterRelayingAndSuccessfulCleanup(
        bool asynchronous
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var probe = new CleanupProbe(1);
        probe.Bind(execution);
        var successfulOwner = new SuccessfulCleanupProbe();

        // Act
        var failure = asynchronous
            ? await GraphReadCleanup.CaptureAsync(probe, null)
            : GraphReadCleanup.Capture(probe, null);

        var relayed = Record.Exception(() => GraphReadCleanup.Throw(failure));
        var preserved = asynchronous
            ? await GraphReadCleanup.CaptureAsync(successfulOwner, relayed)
            : GraphReadCleanup.Capture(successfulOwner, relayed);

        var combined = GraphReadCleanup.Combine(
            null,
            preserved
            ?? throw new InvalidOperationException("The cleanup failure was lost before combination."));

        // Assert
        var cleanupFailure = Assert.IsType<GraphBudgetExceededException>(probe.Failure);
        Assert.Same(cleanupFailure, failure);
        Assert.Same(cleanupFailure, relayed);
        Assert.Same(cleanupFailure, preserved);
        Assert.Same(cleanupFailure, combined);
        Assert.True(cleanupFailure.HasCleanupOrigin);
        Assert.True(execution.IsOwnedBudgetFailure(cleanupFailure));
        Assert.False(execution.IsEligibleBudgetStop(cleanupFailure));
        Assert.Equal(1, probe.DisposeCalls);
        Assert.Equal(1, successfulOwner.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Observes successful disposal without modifying an existing primary error.</summary>
    private sealed class SuccessfulCleanupProbe : IDisposable, IAsyncDisposable
    {
        internal int DisposeCalls { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            Dispose();
        }

        public void Dispose() => DisposeCalls++;
    }

    /// <summary>Fails a real acquisition only after it has been bound to the active forward read.</summary>
    private sealed class CleanupProbe : IDisposable, IAsyncDisposable
    {
        private readonly long _deniedRetainCount;
        private GraphExecutionScope? _execution;

        internal CleanupProbe(
            long deniedRetainCount
        )
        {
            _deniedRetainCount = deniedRetainCount;
        }

        internal GraphBudgetExceededException? Failure { get; private set; }

        internal int DisposeCalls { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            Dispose();
        }

        public void Dispose()
        {
            DisposeCalls++;
            var execution = _execution
                ?? throw new InvalidOperationException("Cleanup ran before the active execution was bound.");

            try
            {
                execution.Retain(_deniedRetainCount);
            }
            catch (GraphBudgetExceededException denied)
            {
                Failure = denied;

                throw;
            }

            throw new InvalidOperationException("The cleanup acquisition unexpectedly succeeded.");
        }

        internal void Bind(
            GraphExecutionScope execution
        )
        {
            if (_execution is not null)
            {
                throw new InvalidOperationException("The cleanup probe was bound more than once.");
            }

            _execution = execution;
        }
    }
}
