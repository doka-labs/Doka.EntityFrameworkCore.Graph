namespace Doka.Graph.Tests;

/// <summary>Provides host-owned collection and independent finite tick expectations for recurrence tests.</summary>
internal static class GraphRecurrenceTestFixtures
{
    internal static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    internal static GraphRecurrence.UtcPeriodic Rule(
        long? start,
        long? end,
        long period,
        long? count = null,
        long? lastStart = null,
        long? hardEnd = null
    ) => new(
        new GraphTimeWindow(
            start is { } first
                ? Utc(first)
                : null,
            end is { } last
                ? Utc(last)
                : null),
        TimeSpan.FromTicks(period),
        new GraphRecurrenceBounds(
            count,
            lastStart is { } bound
                ? Utc(bound)
                : null,
            hardEnd is { } limit
                ? Utc(limit)
                : null));

    internal static GraphWindowSet Cuts(
        params long[] endpoints
    )
    {
        var windows = new GraphTimeWindow[endpoints.Length / 2];

        for (var index = 0; index < windows.Length; index++)
        {
            windows[index] = new GraphTimeWindow(Utc(endpoints[index * 2]), Utc(endpoints[index * 2 + 1]));
        }

        return GraphWindowSet.Create(windows);
    }

    internal static async Task<(GraphTickRange[] Ranges, GraphRecurrenceCoverage Coverage, long? Retained)> DrainAsync(
        PreparedGraphRecurrence rule,
        GraphTickRange coverage,
        GraphWindowSet? cuts,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        var cursor = rule.Open(
            coverage,
            execution,
            cuts is null
                ? null
                : new GraphWindowSetExceptionSource(cuts, 1));

        var ranges = new List<GraphTickRange>();

        try
        {
            while (await cursor.ReadNextAsync(batchSize, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        ranges.Add(batch[index]);
                    }
                }
            }
        }
        finally
        {
            await cursor.DisposeAsync();
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (ranges.ToArray(), cursor.Coverage, execution.RetainedRecords);
    }

    internal static bool[] Points(
        IReadOnlyList<GraphTickRange> ranges,
        int count
    )
    {
        var result = new bool[count];

        for (var point = 0; point < count; point++)
        {
            // WHY: Scan the indexed range result for each literal point without changing the source representation.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < ranges.Count; index++)
            {
                result[point] |= ranges[index].StartInclusive <= point && point < ranges[index].EndExclusive;
            }
        }

        return result;
    }

    internal static bool[] ExplicitOracle(
        int start,
        int width,
        int period,
        int count,
        int lastStart,
        int hardEnd,
        GraphWindowSet? cuts = null,
        int pointCount = 12
    )
    {
        var result = new bool[pointCount];

        // WHY: Small explicit occurrence/tick enumeration is independent of the production index,
        // floor-division, analytic-union and exclusion-skip algorithms.
        for (var occurrence = 0; occurrence < count; occurrence++)
        {
            var first = start + occurrence * period;
            var end = first + width;

            for (var point = 0; point < pointCount; point++)
            {
                if ((lastStart >= 0 && first > lastStart)
                    || (hardEnd >= 0 && point >= hardEnd))
                {
                    continue;
                }

                if (first <= point
                    && point < end
                    && (cuts is null || !cuts.Contains(Utc(point))))
                {
                    result[point] = true;
                }
            }
        }

        return result;
    }

    internal static async Task<GraphTickRange[]> CollectAsync(
        GraphRecurrenceCursor cursor,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        var result = new List<GraphTickRange>();

        while (await cursor.ReadNextAsync(batchSize, cancellationToken) is { } batch)
        {
            using (batch)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    result.Add(batch[index]);
                }
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    internal sealed class ManualClock : TimeProvider
    {
        internal long Ticks { get; set; }
        internal int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            Reads++;

            return Ticks;
        }
    }
}

/// <summary>Observes selected-source reads and cleanup without replacing production selection arithmetic.</summary>
internal sealed class ProbeRecurrenceRanges : IGraphRecurrenceRangeSource
{
    private readonly IGraphRecurrenceRangeSource? _inner;
    private readonly GraphRecurrenceSegment[] _ranges;
    private bool _disposed;
    private int _index;

    internal ProbeRecurrenceRanges(
        params GraphRecurrenceSegment[] ranges
    )
    {
        _ranges = ranges;
    }

    internal ProbeRecurrenceRanges(
        IGraphRecurrenceRangeSource inner
    )
    {
        _inner = inner;
        _ranges = [];
    }

    internal int ReadCalls { get; private set; }
    internal int SkipCalls { get; private set; }
    internal int DisposeCalls { get; private set; }
    internal int MaximumReads { get; init; } = int.MaxValue;
    internal Exception? DisposeFailure { get; init; }
    internal Action? BeforeRead { get; set; }

    public bool HasNext => !_disposed && (_inner?.HasNext ?? _index < _ranges.Length);

    public GraphRecurrenceSegment ReadNext()
    {
        ReadCalls++;

        if (ReadCalls > MaximumReads)
        {
            throw new InvalidOperationException("A proved excluded periodic prefix was replayed.");
        }

        BeforeRead?.Invoke();

        return _inner is { } source
            ? source.ReadNext()
            : _ranges[_index++];
    }

    public void SkipBefore(
        long endExclusive
    )
    {
        SkipCalls++;

        if (_inner is { } source)
        {
            source.SkipBefore(endExclusive);

            return;
        }

        while (_index < _ranges.Length
            && _ranges[_index].End is { } end
            && end <= endExclusive)
        {
            _index++;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeCalls++;
        var failure = GraphReadCleanup.Capture(_inner, null);

        if (DisposeFailure is { } cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }
}

/// <summary>Exercises real asynchronous exception-source suspension, bounded payloads and fault identities.</summary>
internal sealed class ProbeRecurrenceExceptions : IGraphRecurrenceExceptionSource
{
    private readonly GraphWindowSetExceptionSource _inner;

    internal ProbeRecurrenceExceptions(
        GraphWindowSet windows,
        int batchSize = 1
    )
    {
        _inner = new GraphWindowSetExceptionSource(windows, batchSize);
    }

    internal TaskCompletionSource? OpenGate { get; init; }
    internal TaskCompletionSource? ReadGate { get; init; }
    internal TaskCompletionSource? DisposeGate { get; init; }
    internal Exception? ReadFailure { get; init; }
    internal int ReadFailureOnCall { get; init; } = 1;
    internal Action? BeforeReadFailure { get; init; }
    internal Exception? DisposeFailure { get; init; }
    internal int OpenCalls { get; private set; }
    internal int ReadCalls { get; private set; }
    internal int DisposeCalls { get; private set; }
    internal int LiveCursors { get; private set; }
    internal bool ReadStarted { get; private set; }
    internal bool ReadInProgress { get; private set; }
    internal bool DisposeStarted { get; private set; }

    public async ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        OpenCalls++;

        if (OpenGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        var cursor = await _inner.OpenAsync(coverage, execution, cancellationToken);
        LiveCursors++;

        return new Cursor(this, cursor);
    }

    private sealed class Cursor : IGraphRecurrenceExceptionCursor
    {
        private readonly IGraphRecurrenceExceptionCursor _inner;
        private readonly ProbeRecurrenceExceptions _owner;
        private bool _disposed;

        internal Cursor(
            ProbeRecurrenceExceptions owner,
            IGraphRecurrenceExceptionCursor inner
        )
        {
            _owner = owner;
            _inner = inner;
        }

        public async ValueTask<GraphWindowBatch?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _owner.ReadCalls++;
            _owner.ReadStarted = true;
            _owner.ReadInProgress = true;

            try
            {
                if (_owner.ReadGate is { } gate)
                {
                    await gate.Task.WaitAsync(cancellationToken);
                }

                if (_owner.ReadFailure is { } failure
                    && _owner.ReadCalls == _owner.ReadFailureOnCall)
                {
                    _owner.BeforeReadFailure?.Invoke();

                    throw failure;
                }

                return await _inner.ReadAsync(cancellationToken);
            }
            finally
            {
                _owner.ReadInProgress = false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.DisposeStarted = true;

            if (_owner.DisposeGate is { } gate)
            {
                await gate.Task;
            }

            _owner.DisposeCalls++;
            _owner.LiveCursors--;
            var failure = await GraphReadCleanup.CaptureAsync(_inner, null);

            if (_owner.DisposeFailure is { } cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
