namespace Doka.Graph;

/// <summary>Adapts shared UTC selection to availability, keeping the analytic connected-union path.</summary>
internal sealed class UtcPeriodCursor : IGraphRecurrenceRangeSource
{
    private readonly bool _connected;
    private readonly PreparedGraphRecurrence _rule;
    private bool _disposed;
    private bool _hasNext;
    private UtcPeriodOccurrenceCursor _occurrences;

    /// <summary>Shares optional execution observation with actual original-index selection.</summary>
    internal UtcPeriodCursor(
        PreparedGraphRecurrence rule,
        GraphTickRange effectiveCoverage,
        GraphExecutionScope? execution = null
    )
    {
        _rule = rule;
        var maximum = GraphRecurrenceContribution.LastPeriodicIndex(rule);

        if (effectiveCoverage.IsEmpty
            || (maximum is { } bound && bound < 0))
        {
            return;
        }

        _connected = UtcPeriodOccurrenceCursor.IsConnected(rule);

        if (_connected)
        {
            var union = UtcPeriodOccurrenceCursor.ConnectedUnion(rule);
            _hasNext = (union.Start is null || union.Start < effectiveCoverage.EndExclusive)
                && (union.End is null || union.End > effectiveCoverage.StartInclusive);
        }
        else
        {
            var indices = GraphRecurrenceContribution.PeriodicIndices(
                rule,
                rule.FirstWindow.Start!.Value.Ticks,
                rule.FirstWindow.End!.Value.Ticks,
                effectiveCoverage);

            _occurrences = new UtcPeriodOccurrenceCursor(rule, indices, execution);
            _hasNext = _occurrences.HasNextFor(CancellationToken.None);
        }
    }

    public bool HasNext => !_disposed && _hasNext;

    public GraphRecurrenceSegment ReadNext()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_hasNext)
        {
            throw new InvalidOperationException("The UTC source has no further selected range.");
        }

        if (_connected)
        {
            _hasNext = false;

            return UtcPeriodOccurrenceCursor.ConnectedUnion(_rule);
        }

        var occurrence = _occurrences.ReadNextFor(CancellationToken.None);
        _hasNext = _occurrences.HasNextFor(CancellationToken.None);

        return new GraphRecurrenceSegment(occurrence.OriginalStart, occurrence.OriginalEnd);
    }

    public void SkipBefore(
        long endExclusive
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_connected && _hasNext)
        {
            _occurrences.SkipBefore(endExclusive);
            _hasNext = _occurrences.HasNextFor(CancellationToken.None);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _hasNext = false;
        _occurrences.Dispose();
    }
}
