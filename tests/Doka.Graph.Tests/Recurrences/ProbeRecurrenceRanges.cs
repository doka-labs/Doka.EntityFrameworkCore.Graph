namespace Doka.Graph.Tests;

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
