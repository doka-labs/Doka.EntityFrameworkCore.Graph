namespace Doka.Graph;

/// <summary>Selects actual UTC indices; analytic union never becomes a fictitious phase-bearing occurrence.</summary>
internal struct UtcPeriodOccurrenceCursor : IDisposable
{
    private readonly PreparedGraphRecurrence _rule;
    private readonly GraphExecutionScope? _execution;
    private readonly Int128 _last;
    private bool _disposed;

    internal UtcPeriodOccurrenceCursor(
        PreparedGraphRecurrence rule,
        GraphPeriodicIndexRange indices,
        GraphExecutionScope? execution = null
    )
    {
        if (indices.Last is not { } last)
        {
            throw new ArgumentException("Original UTC enumeration requires a proved finite index interval.");
        }

        _rule = rule;
        _execution = execution;
        NextIndex = indices.First;
        _last = last;
        ObserveSkipped(0, NextIndex);
    }

    /// <summary>Gets the next actual absolute index for a producer's exact future-start lower bound.</summary>
    internal Int128 NextIndex { get; private set; }

    internal bool HasNextFor(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        _execution?.Checkpoint(cancellationToken);

        return !_disposed && NextIndex <= _last;
    }

    /// <summary>Constructs the receiving owner's already reserved original selection.</summary>
    internal GraphRecurrenceOccurrence ReadNextFor(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!HasNextFor(cancellationToken))
        {
            throw new InvalidOperationException("The UTC selector has no further original occurrence.");
        }

        var position = NextIndex++;
        var offset = position * _rule.PeriodTicks;
        _execution?.Observations?.RecordWork(GraphObservationMetric.UtcPositionsSelected);

        return new GraphRecurrenceOccurrence(
            _rule,
            position,
            _rule.FirstWindow.Start is { } start
                ? start.Ticks + offset
                : null,
            _rule.FirstWindow.End is { } end
                ? end.Ticks + offset
                : null);
    }

    internal void SkipBefore(
        long endExclusive
    )
    {
        if (_rule.FirstWindow.End is { } end)
        {
            var previous = NextIndex;
            NextIndex = Int128.Max(
                NextIndex,
                GraphRecurrenceContribution.FloorDivide(
                    (Int128)endExclusive - end.Ticks,
                    _rule.PeriodTicks)
                + 1);

            ObserveSkipped(previous, NextIndex);
        }
    }

    /// <summary>Counts only finite valid indices skipped by real selection arithmetic.</summary>
    private readonly void ObserveSkipped(
        Int128 previous,
        Int128 next
    )
    {
        if (_execution?.Observations is not { } observations)
        {
            return;
        }

        var limit = _last == Int128.MaxValue
            ? _last
            : _last + 1;

        var count = Int128.Max(0, Int128.Min(next, limit) - Int128.Max(0, previous));

        if (count > long.MaxValue)
        {
            observations.Invalidate(GraphObservationInvalidity.ArithmeticOverflow);
        }
        else
        {
            observations.RecordWork(GraphObservationMetric.UtcPositionsSkipped, (long)count);
        }
    }

    /// <summary>Recognizes connected selected availability without enumerating its original indices.</summary>
    internal static bool IsConnected(
        PreparedGraphRecurrence rule
    ) => rule.FirstWindow.Start is null
        || rule.FirstWindow.End is null
        || rule.PeriodTicks <= rule.FirstWindow.End.Value.Ticks - rule.FirstWindow.Start.Value.Ticks;

    /// <summary>Returns the exact selected union while preserving true finite endpoints.</summary>
    internal static GraphRecurrenceSegment ConnectedUnion(
        PreparedGraphRecurrence rule
    )
    {
        var maximum = GraphRecurrenceContribution.LastPeriodicIndex(rule);
        Int128? start = rule.FirstWindow.Start is { } first
            ? first.Ticks
            : null;

        Int128? end = rule.FirstWindow.End is { } last && maximum is { } index
            ? last.Ticks + index * rule.PeriodTicks
            : null;

        return new GraphRecurrenceSegment(start, end);
    }

    public void Dispose() => _disposed = true;
}
