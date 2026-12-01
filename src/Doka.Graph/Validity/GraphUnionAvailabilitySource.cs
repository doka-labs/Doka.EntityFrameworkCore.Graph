namespace Doka.Graph;

/// <summary>Merges independently owned availability contributions under their actual coverage proofs.</summary>
internal sealed class GraphUnionAvailabilitySource : IGraphJourneyAvailabilitySource
{
    private readonly IGraphJourneyAvailabilitySource[] _sources;

    internal GraphUnionAvailabilitySource(
        IReadOnlyList<IGraphJourneyAvailabilitySource> sources
    )
    {
        _sources = new IGraphJourneyAvailabilitySource[sources.Count];

        for (var index = 0; index < sources.Count; index++)
        {
            _sources[index] = sources[index];
        }
    }

    public bool IsUnbounded
    {
        get
        {
            // WHY: Stop at the first unbounded source without evaluating later source contracts.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var source in _sources)
            {
                if (source.IsUnbounded)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var cursor = new Cursor(_sources.Length, demand, execution);

        try
        {
            for (var index = 0; index < _sources.Length; index++)
            {
                execution.Retain(1, GraphRetainedRole.TemporalContinuation);
                cursor.Reserved++;
                cursor.Sources[index] = await _sources[index]
                    .OpenAsync(demand, execution, cancellationToken)
                    .ConfigureAwait(false);
            }

            return cursor;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(cursor, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly bool[] _ended;
        private readonly GraphExecutionScope _execution;
        private readonly GraphJourneyWindowBatch?[] _heads;
        private readonly GraphJourneyTemporalCoverage?[] _previous;
        private bool _disposed;
        private bool _mergedReserved;

        internal Cursor(
            int count,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            Sources = new IGraphJourneyAvailabilityCursor?[count];
            _heads = new GraphJourneyWindowBatch?[count];
            _previous = new GraphJourneyTemporalCoverage?[count];
            _ended = new bool[count];
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        internal IGraphJourneyAvailabilityCursor?[] Sources { get; }
        internal int Reserved { get; set; }
        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
            GraphJourneyWindowBatch? output = null;

            try
            {
                _execution.Checkpoint(cancellationToken);

                if (Coverage.IsComplete)
                {
                    return null;
                }

                while (true)
                {
                    var selected = await SelectAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (selected < 0)
                    {
                        Coverage = new GraphJourneyTemporalCoverage(
                            _demand,
                            _demand.EndExclusive,
                            true,
                            IsExhausted());

                        return output;
                    }

                    _execution.Retain(1, GraphRetainedRole.AvailabilityWorkingRow);
                    _mergedReserved = true;
                    var merged = Take(selected);

                    while (true)
                    {
                        selected = await SelectAsync(cancellationToken)
                            .ConfigureAwait(false);

                        if (selected < 0
                            || (merged.EndExclusive is { } end
                                && _heads[selected]![0].StartInclusive is { } start
                                && start > end))
                        {
                            break;
                        }

                        var next = Take(selected);
                        var upper = merged.EndExclusive is null || next.EndExclusive is null
                            ? null
                            : (BigInteger?)BigInteger.Max(merged.EndExclusive.Value, next.EndExclusive.Value);

                        merged = new GraphJourneyTemporalRange(merged.StartInclusive, upper);
                    }

                    output ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
                    output.Append(merged.StartInclusive, merged.EndExclusive);
                    _execution.Release(1, GraphRetainedRole.AvailabilityWorkingRow);
                    _mergedReserved = false;

                    if (output.Count == maximumWindows)
                    {
                        var complete = IsEnded();
                        var proven = complete
                            ? _demand.EndExclusive
                            : Math.Max(
                                _demand.StartInclusive,
                                (long)BigInteger.Min(
                                    merged.EndExclusive ?? _demand.EndExclusive,
                                    _demand.EndExclusive));

                        Coverage = new GraphJourneyTemporalCoverage(
                            _demand,
                            proven,
                            complete,
                            complete && IsExhausted());

                        return output;
                    }
                }
            }
            catch (Exception primary)
            {
                var failure = GraphReadCleanup.Capture(output, primary);
                GraphReadCleanup.Throw(
                    await GraphReadCleanup
                        .CaptureAsync(this, failure)
                        .ConfigureAwait(false));

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;

            for (var index = 0; index < Sources.Length; index++)
            {
                failure = GraphReadCleanup.Capture(_heads[index], failure);
                _heads[index] = null;
                failure = await GraphReadCleanup
                    .CaptureAsync(Sources[index], failure)
                    .ConfigureAwait(false);

                Sources[index] = null;
            }

            failure = GraphReadCleanup.Release(_execution, Reserved, failure, GraphRetainedRole.TemporalContinuation);
            Reserved = 0;

            if (_mergedReserved)
            {
                failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.AvailabilityWorkingRow);
                _mergedReserved = false;
            }

            GraphReadCleanup.Throw(failure);
        }

        private async ValueTask<int> SelectAsync(
            CancellationToken cancellationToken
        )
        {
            var selected = -1;

            for (var index = 0; index < Sources.Length; index++)
            {
                _execution.Checkpoint(cancellationToken);

                if (_heads[index] is null
                    && !_ended[index])
                {
                    var source = Sources[index]!;
                    var batch = await source
                        .ReadAsync(1, cancellationToken)
                        .ConfigureAwait(false);

                    _heads[index] = batch;
                    source.Coverage.ValidateProgress(_demand, _previous[index], batch is null);
                    _previous[index] = source.Coverage;

                    if (batch is null)
                    {
                        _ended[index] = true;
                    }
                    else if (batch.Count != 1)
                    {
                        throw new InvalidOperationException("A bounded availability head requires one positive row.");
                    }
                }

                if (_heads[index] is not { } head)
                {
                    continue;
                }

                if (selected < 0
                    || head[0].StartInclusive is null
                    || (_heads[selected]![0].StartInclusive is { } current
                        && head[0].StartInclusive < current))
                {
                    selected = index;
                }
            }

            return selected;
        }

        private GraphJourneyTemporalRange Take(
            int index
        )
        {
            var batch = _heads[index]!;
            var value = batch[0];
            _heads[index] = null;
            batch.Dispose();

            return value;
        }

        private bool IsEnded()
        {
            // WHY: The owned end flags determine completion directly without reading source coverage again.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var ended in _ended)
            {
                if (!ended)
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsExhausted()
        {
            // WHY: Stop on the first missing or unexhausted cursor while preserving coverage access order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var source in Sources)
            {
                if (source is null
                    || !source.Coverage.IsSourceExhausted)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
