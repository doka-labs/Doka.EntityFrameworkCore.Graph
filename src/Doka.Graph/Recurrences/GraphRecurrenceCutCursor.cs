namespace Doka.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns canonical arbitrary-order true-bound cuts for recurrence and duration consumers.</summary>
internal sealed class GraphRecurrenceCutCursor : IAsyncDisposable
{
    private readonly List<GraphJourneyTemporalRange> _cuts = [];
    private readonly GraphTickRange _demand;
    private readonly GraphExecutionScope _execution;
    private readonly IGraphJourneyAvailabilitySource? _trueSource;
    private bool _capacityClosed;
    private bool _disposed;
    private bool _innerReserved;
    private bool _prepared;
    private IGraphJourneyAvailabilityCursor? _trueCursor;

    private GraphRecurrenceCutCursor(
        IGraphJourneyAvailabilitySource? trueSource,
        GraphTickRange demand,
        GraphExecutionScope execution
    )
    {
        _trueSource = trueSource;
        _demand = demand;
        _execution = execution;
        Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
    }

    // WHY: Each assignment constructs a validated GraphJourneyTemporalCoverage; the retained value has no reader yet.
    // ReSharper disable once UnusedAutoPropertyAccessor.Global
    internal GraphJourneyTemporalCoverage Coverage { get; private set; }

    /// <summary>Gets canonical true cuts only after complete demanded input has been normalized.</summary>
    internal int Count => _prepared
        ? _cuts.Count
        : throw new InvalidOperationException("Cuts are not prepared.");

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GraphReadCleanup.Throw(
            await DisposeOwnersAsync(null)
                .ConfigureAwait(false));
    }

    /// <summary>Binds raw true cuts without imposing a canonical input order on the source.</summary>
    internal static ValueTask<GraphRecurrenceCutCursor> OpenAsync(
        IGraphJourneyAvailabilitySource? source,
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult(new GraphRecurrenceCutCursor(source, demand, execution));
    }

    internal GraphJourneyTemporalRange GetCut(
        int index
    ) => _cuts[index];

    /// <summary>Completes arbitrary-order input before claiming any no-cut prefix.</summary>
    internal async ValueTask PrepareAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var linked = GraphRecurrenceCancellation.Link(_execution, ref cancellationToken);
        _execution.Checkpoint(cancellationToken);

        if (_prepared)
        {
            return;
        }

        if (_trueSource is null)
        {
            _prepared = true;
            Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);

            return;
        }

        try
        {
            _execution.Retain(1, GraphRetainedRole.SourceCursor);
            _innerReserved = true;
            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            _trueCursor = await _trueSource
                    .OpenAsync(_demand, _execution, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new InvalidOperationException("The true exception source returned a null cursor.");

            GraphJourneyTemporalCoverage? previous = null;
            var coverage = default(GraphJourneyTemporalCoverage);

            while (true)
            {
                _execution.Checkpoint(cancellationToken);
                _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
                var batch = await _trueCursor
                    .ReadAsync(32, cancellationToken)
                    .ConfigureAwait(false);

                if (batch is null)
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceEofs);
                }
                else
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityRowsReturned, batch.Count);
                }

                Exception? failure = null;

                try
                {
                    coverage = _trueCursor.Coverage;
                    coverage.ValidateProgress(_demand, previous, batch is null);
                    previous = coverage;

                    if (batch is not null)
                    {
                        if (batch.Count == 0)
                        {
                            throw new InvalidOperationException("True exception EOF must not be an empty batch.");
                        }

                        for (var index = 0; index < batch.Count; index++)
                        {
                            _execution.Checkpoint(cancellationToken);
                            _execution.Retain(1, GraphRetainedRole.CutRow);
                            var observations = _execution.Observations;
                            var capacity = observations is null
                                ? 0
                                : _cuts.Capacity;

                            try
                            {
                                _cuts.Add(batch[index]);
                                observations?.RecordWork(GraphObservationMetric.CutsCopied);

                                if (observations is not null)
                                {
                                    var domain = batch[index];

                                    if (domain.StartInclusive is { } first)
                                    {
                                        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in first);
                                    }

                                    if (domain.EndExclusive is { } last)
                                    {
                                        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in last);
                                    }
                                }
                            }
                            catch (Exception primary)
                            {
                                GraphReadCleanup.Throw(
                                    GraphReadCleanup.Release(
                                        _execution,
                                        1,
                                        primary,
                                        GraphRetainedRole.CutRow));
                            }
                            finally
                            {
                                observations?.ChangeCapacity(GraphObservationStorage.CutRows, capacity, _cuts.Capacity);
                            }
                        }
                    }
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, failure));

                if (batch is null)
                {
                    break;
                }
            }

            Normalize(cancellationToken);
            _prepared = true;
            Coverage = coverage;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await DisposeOwnersAsync(primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Sorts in place with direct checkpoints so budget/cancellation identities are never wrapped.</summary>
    private void Normalize(
        CancellationToken cancellationToken
    )
    {
        if (_cuts.Count < 2)
        {
            return;
        }

        _execution.Retain(1, GraphRetainedRole.Scratch);
        Exception? failure = null;

        try
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CutsSorted, _cuts.Count);

            // WHY: Build the heap bottom-up so each parent's child heaps are already established.
            for (var root = _cuts.Count / 2 - 1; root >= 0; root--)
            {
                Sift(root, _cuts.Count, cancellationToken);
            }

            // WHY: Each extraction fixes the next sorted suffix slot and sifts only the remaining heap prefix.
            for (var end = _cuts.Count - 1; end > 0; end--)
            {
                (_cuts[0], _cuts[end]) = (_cuts[end], _cuts[0]);
                Sift(0, end, cancellationToken);
            }

            var count = 1;

            // WHY: Merge into the already scanned prefix before retiring the duplicate rows at the tail.
            for (var index = 1; index < _cuts.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var previous = _cuts[count - 1];
                var next = _cuts[index];

                if (previous.EndExclusive is null
                    || next.StartInclusive is null
                    || next.StartInclusive <= previous.EndExclusive)
                {
                    var end = GraphRecurrenceContribution.CompareEnds(previous.EndExclusive, next.EndExclusive) >= 0
                        ? previous.EndExclusive
                        : next.EndExclusive;

                    _cuts[count - 1] = new GraphJourneyTemporalRange(previous.StartInclusive, end);
                }
                else
                {
                    _cuts[count++] = next;
                }
            }

            var removed = _cuts.Count - count;
            _cuts.RemoveRange(count, removed);
            _execution.Release(removed, GraphRetainedRole.CutRow);
            _execution.Observations?.RecordWork(GraphObservationMetric.CutsMerged, removed);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.Scratch));
    }

    private void Sift(
        int root,
        int count,
        CancellationToken cancellationToken
    )
    {
        while (root < count / 2)
        {
            _execution.Checkpoint(cancellationToken);
            var child = root * 2 + 1;

            if (child + 1 < count
                && Compare(_cuts[child], _cuts[child + 1]) < 0)
            {
                child++;
            }

            if (Compare(_cuts[root], _cuts[child]) >= 0)
            {
                return;
            }

            (_cuts[root], _cuts[child]) = (_cuts[child], _cuts[root]);
            root = child;
        }
    }

    private static int Compare(
        GraphJourneyTemporalRange left,
        GraphJourneyTemporalRange right
    )
    {
        var start = GraphRecurrenceContribution.CompareStarts(left.StartInclusive, right.StartInclusive);

        return start != 0
            ? start
            : GraphRecurrenceContribution.CompareEnds(left.EndExclusive, right.EndExclusive);
    }

    private async ValueTask<Exception?> DisposeOwnersAsync(
        Exception? primary
    )
    {
        var failure = primary;
        var source = _trueCursor;
        _trueCursor = null;

        if (source is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(source, failure)
            .ConfigureAwait(false);

        if (_innerReserved)
        {
            _innerReserved = false;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.SourceCursor);
        }

        var capacity = _execution.Observations is null
            ? 0
            : _cuts.Capacity;

        var count = _cuts.Count;
        _cuts.Clear();

        try
        {
            _cuts.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        if (!_capacityClosed)
        {
            // WHY: Repeated real cleanup still runs if trimming failed; the active capacity ends only once.
            _capacityClosed = true;
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.CutRows, capacity, 0);
        }

        return GraphReadCleanup.Release(_execution, count, failure, GraphRetainedRole.CutRow);
    }
}
