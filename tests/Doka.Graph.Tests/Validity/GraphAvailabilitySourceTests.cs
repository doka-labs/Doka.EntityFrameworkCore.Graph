namespace Doka.Graph.Tests;

public sealed class GraphAvailabilitySourceTests
{
    [Fact]
    public async Task OpenAsync_FiniteDemand_PreservesTrueBoundsAndWithholdsUndisclosedFutureTail()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new GraphWindowSetAvailabilitySource(
            GraphWindowSet.Create([new GraphTimeWindow(null, Utc(5)), new GraphTimeWindow(Utc(20), null)]));

        var demand = new GraphTickRange(1, 4);

        // Act
        await using (var cursor = await source.OpenAsync(demand, execution, TestContext.Current.CancellationToken))
        {
            using var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
            var coverageAfterFirstRead = cursor.Coverage;
            using var batchAfterCompleteCoverage = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(batch);
            Assert.Equal(1, batch.Count);
            Assert.Null(batch[0].StartInclusive);
            Assert.Equal((BigInteger)5, batch[0].EndExclusive);
            Assert.True(coverageAfterFirstRead.IsComplete);
            Assert.False(coverageAfterFirstRead.IsSourceExhausted);
            Assert.Null(batchAfterCompleteCoverage);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public async Task OpenAsync_CompositeRecurrenceAndFiniteSources_MatchIndependentTickOracle(
        int maximum
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var finite = new GraphWindowSetAvailabilitySource(GraphWindowSet.Create([new GraphTimeWindow(Utc(3), Utc(7))]));
        var periodic = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(Utc(0), Utc(4)),
                TimeSpan.FromTicks(6),
                new GraphRecurrenceBounds(3, null, null)));

        var cuts = new GraphWindowSetAvailabilitySource(GraphWindowSet.Create([new GraphTimeWindow(Utc(2), Utc(8))]));
        var recurrence = new GraphRecurrenceAvailabilitySource(periodic, cuts);
        var source = new GraphUnionAvailabilitySource([finite, recurrence]);
        var actual = new bool[20];

        // Act
        await using (var cursor = await source.OpenAsync(
            new GraphTickRange(0, 20),
            execution,
            TestContext.Current.CancellationToken))
        {
            GraphJourneyTemporalCoverage? previous = null;
            BigInteger? priorEnd = null;

            while (true)
            {
                using var batch = await cursor.ReadAsync(maximum, TestContext.Current.CancellationToken);
                cursor.Coverage.ValidateProgress(new GraphTickRange(0, 20), previous, batch is null);
                previous = cursor.Coverage;

                if (batch is null)
                {
                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    var window = batch[index];

                    if (priorEnd is { } prior)
                    {
                        Assert.True(window.StartInclusive > prior);
                    }

                    priorEnd = window.EndExclusive;

                    for (var tick = 0; tick < actual.Length; tick++)
                    {
                        actual[tick] |= window.Contains(tick);
                    }
                }
            }

            Assert.True(cursor.Coverage.HasCompleteGlobalTailProof);
        }

        // Assert
        for (var tick = 0; tick < actual.Length; tick++)
        {
            var recurring = tick < 16 && tick % 6 < 4 && tick is not (>= 2 and < 8);
            Assert.Equal(recurring || tick is >= 3 and < 7, actual[tick]);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task OpenAsync_Empty_UnionProvesDemandAndGlobalTailWithoutInventingUnboundedAvailability()
    {
        // Arrange
        var source = new GraphUnionAvailabilitySource([]);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        await using var cursor = await source.OpenAsync(
            new GraphTickRange(0, 10),
            execution,
            TestContext.Current.CancellationToken);

        using var batch = await cursor.ReadAsync(2, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(source.IsUnbounded);
        Assert.Null(batch);
        Assert.True(cursor.Coverage.HasCompleteGlobalTailProof);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Composite_RejectsFalseDemandEofAndReleasesAlreadyOpenedSources()
    {
        // Arrange
        var invalid = new IncompleteSource();
        var source = new GraphUnionAvailabilitySource(
        [
            new GraphWindowSetAvailabilitySource(GraphWindowSet.Unbounded), invalid,
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 10),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var failure =
            await Record.ExceptionAsync(async () => await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(1, invalid.Disposed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Composite_PreservesCancellationIdentityAndReleasesHeldHeads()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var interrupted = new CancellationSource(cancellation);
        var source = new GraphUnionAvailabilitySource(
        [
            new GraphWindowSetAvailabilitySource(GraphWindowSet.Unbounded), interrupted,
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellation.Token);

        var cursor = await source.OpenAsync(new GraphTickRange(0, 10), execution, cancellation.Token);

        // Act
        var failure = await Record.ExceptionAsync(async () => await cursor.ReadAsync(1, cancellation.Token));
        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Equal(1, interrupted.Disposed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private sealed class IncompleteSource : IGraphJourneyAvailabilitySource
    {
        internal int Disposed { get; private set; }
        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly IncompleteSource _owner;

            internal Cursor(
                IncompleteSource owner,
                GraphTickRange demand
            )
            {
                _owner = owner;
                Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            ) => ValueTask.FromResult<GraphJourneyWindowBatch?>(null);

            public ValueTask DisposeAsync()
            {
                _owner.Disposed++;

                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class CancellationSource : IGraphJourneyAvailabilitySource
    {
        private readonly CancellationTokenSource _cancellation;

        internal CancellationSource(
            CancellationTokenSource cancellation
        )
        {
            _cancellation = cancellation;
        }

        internal int Disposed { get; private set; }
        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly CancellationSource _owner;

            internal Cursor(
                CancellationSource owner,
                GraphTickRange demand
            )
            {
                _owner = owner;
                Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _owner._cancellation.Cancel();
                cancellationToken.ThrowIfCancellationRequested();

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync()
            {
                _owner.Disposed++;

                return ValueTask.CompletedTask;
            }
        }
    }
}
