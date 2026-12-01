namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Streams selected recurrence ranges through common exceptions and truthful coverage.</summary>
internal sealed class GraphRecurrenceCursor : IAsyncDisposable
{
    private readonly GraphTickRange _effectiveCoverage;
    private readonly GraphExecutionScope _execution;
    private bool _complete;
    private bool _disposed;
    private GraphFiniteRecurrenceCuts? _exceptionCursor;
    private bool _exceptionCursorReserved;
    private IGraphRecurrenceExceptionSource? _exceptionSource;
    private bool _exceptionsEnded;
    private bool _exceptionsOpened;
    private bool _hasCut;
    private bool _hasSegment;
    private long _provenUntil;
    private GraphRecurrenceUnion _ranges;
    private GraphRecurrenceSegment _segment;

    /// <summary>Creates fixed control state; actual selected records and readers are acquired on demand.</summary>
    internal GraphRecurrenceCursor(
        PreparedGraphRecurrence rule,
        GraphTickRange coverage,
        GraphExecutionScope execution,
        IGraphRecurrenceExceptionSource? exceptions = null
    ) : this(
        new UtcPeriodCursor(rule, GraphRecurrenceContribution.EffectiveCoverage(coverage, rule.Bounds)),
        coverage,
        GraphRecurrenceContribution.EffectiveCoverage(coverage, rule.Bounds),
        execution,
        exceptions) { }

    /// <summary>Binds a selected source to the common pipeline without storing the binding in rule metadata.</summary>
    internal GraphRecurrenceCursor(
        IGraphRecurrenceRangeSource source,
        GraphTickRange requestedCoverage,
        GraphTickRange effectiveCoverage,
        GraphExecutionScope execution,
        IGraphRecurrenceExceptionSource? exceptions = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(execution);

        if (effectiveCoverage.StartInclusive != requestedCoverage.StartInclusive
            || effectiveCoverage.EndExclusive > requestedCoverage.EndExclusive)
        {
            throw new ArgumentException("Effective coverage must be an initial restriction of the request.");
        }

        RequestedCoverage = requestedCoverage;
        _effectiveCoverage = effectiveCoverage;
        _execution = execution;
        _ranges = new GraphRecurrenceUnion(source, effectiveCoverage, execution, finite: true);
        _exceptionSource = exceptions;
        _provenUntil = requestedCoverage.StartInclusive;
    }

    /// <summary>Gets the finite requested coverage; completion never claims mathematical source exhaustion.</summary>
    private GraphTickRange RequestedCoverage { get; }

    /// <summary>Gets coverage committed only when output or complete EOF was successfully handed off.</summary>
    internal GraphRecurrenceCoverage Coverage => new(
        RequestedCoverage,
        _provenUntil,
        _complete
    );

    /// <summary>Gets whether cleanup failed, independently of whether its exception happens to name a budget.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = await DisposeOwnersAsync(null)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Returns a bounded owned batch or proved coverage EOF without an EOF-only batch.</summary>
    internal async ValueTask<GraphWindowBatch?> ReadNextAsync(
        int maximumWindows,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
        GraphWindowBatch? output = null;
        CancellationTokenSource? linkedCancellation = null;

        try
        {
            Checkpoint(cancellationToken);

            if (_complete)
            {
                return null;
            }

            linkedCancellation = GraphRecurrenceCancellation.Link(_execution, ref cancellationToken);

            while (true)
            {
                Checkpoint(cancellationToken);

                if (!_hasSegment
                    && !LoadCanonicalSegment(cancellationToken))
                {
                    // WHY: The final source record can consume time or observe cancellation even
                    // when clipping removes it. Check before the proof; cleanup itself stays unbounded.
                    Checkpoint(cancellationToken);
                    var cleanup = await DisposeOwnersAsync(null)
                        .ConfigureAwait(false);

                    GraphReadCleanup.Throw(cleanup);
                    _complete = true;
                    _provenUntil = RequestedCoverage.EndExclusive;

                    return output;
                }

                var start = checked((long)_segment.Start!.Value);
                var end = checked((long)_segment.End!.Value);

                if (!await EnsureCutAsync(start, cancellationToken)
                    .ConfigureAwait(false))
                {
                    Append(ref output, maximumWindows, start, end);
                    ReleaseSegment();
                }
                else
                {
                    ApplyCut(ref output, maximumWindows, start, end, cancellationToken);
                }

                if (output?.Count == maximumWindows)
                {
                    // WHY: Commit only handed-off output. Failure during later work leaves this
                    // watermark intact, and the next EOF proof requires no invented output record.
                    _provenUntil = output[^1].EndExclusive;

                    return output;
                }
            }
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Capture(output, primary);
            CleanupFailed |= !ReferenceEquals(failure, primary);
            failure = await DisposeOwnersAsync(failure)
                .ConfigureAwait(false);

            _disposed = true;
            GraphReadCleanup.Throw(failure);

            throw;
        }
        finally
        {
            linkedCancellation?.Dispose();
        }
    }

    /// <summary>Applies the current exception cut to the segment, appending any uncut prefix.</summary>
    private void ApplyCut(
        ref GraphWindowBatch? output,
        int maximumWindows,
        long start,
        long end,
        CancellationToken cancellationToken
    )
    {
        var cut = _exceptionCursor!.Current;
        var cutStart = cut.StartInclusive;
        var cutEnd = cut.EndExclusive;

        if (cutStart >= end)
        {
            Append(ref output, maximumWindows, start, end);
            ReleaseSegment();
        }
        else
        {
            if (GraphRecurrenceContribution.PrefixBeforeCut(start, end, cutStart, out var prefixEnd))
            {
                Append(ref output, maximumWindows, start, prefixEnd);
            }

            var remainingStart = Math.Min(end, cutEnd);
            _segment.AdvanceTo(remainingStart);

            if (remainingStart == end)
            {
                ReleaseSegment();
                SkipExcludedSourcePrefix(cutEnd, cancellationToken);
            }
        }
    }

    /// <summary>Transfers one canonical union row from the shared source owner.</summary>
    private bool LoadCanonicalSegment(
        CancellationToken cancellationToken
    )
    {
        if (!_ranges.MoveNext(cancellationToken))
        {
            return false;
        }

        _segment = _ranges.TakeCurrent();
        _hasSegment = true;

        return true;
    }

    /// <summary>Consumes the shared finite cut owner without cloning exception validation or readers.</summary>
    private async ValueTask<bool> EnsureCutAsync(
        long start,
        CancellationToken cancellationToken
    )
    {
        if (!_exceptionsOpened)
        {
            _exceptionsOpened = true;

            if (_exceptionSource is null)
            {
                _exceptionsEnded = true;

                return false;
            }

            _execution.Retain(1);
            _exceptionCursorReserved = true;
            _exceptionCursor = new GraphFiniteRecurrenceCuts(_exceptionSource, _effectiveCoverage, _execution);
        }

        while (!_exceptionsEnded)
        {
            Checkpoint(cancellationToken);

            if (_hasCut && _exceptionCursor!.Current.EndExclusive > start)
            {
                return true;
            }

            _hasCut = await _exceptionCursor!
                .MoveNextAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!_hasCut)
            {
                _exceptionsEnded = true;
                GraphReadCleanup.Throw(
                    await CloseExceptionCursorAsync(null)
                        .ConfigureAwait(false));
            }
        }

        return false;
    }

    /// <summary>Skips only future selected ranges proved wholly covered by the current rule-owned exception.</summary>
    private void SkipExcludedSourcePrefix(
        long cutEnd,
        CancellationToken cancellationToken
    ) => _ranges.SkipBefore(cutEnd, cancellationToken);

    /// <summary>Reserves before constructing output for a proved positive fragment.</summary>
    private void Append(
        ref GraphWindowBatch? output,
        int capacity,
        long start,
        long end
    )
    {
        output ??= new GraphWindowBatch(_execution, capacity);
        output.Append(start, end);
    }

    /// <summary>Releases the current record only after its final use and clears its payload first.</summary>
    private void ReleaseSegment()
    {
        _segment = default;
        _hasSegment = false;
        _execution.Release(1);
    }

    /// <summary>Closes the actual exception owner before releasing its separate administration record.</summary>
    private async ValueTask<Exception?> CloseExceptionCursorAsync(
        Exception? primary
    )
    {
        var owner = _exceptionCursor;
        _exceptionCursor = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(owner, primary)
            .ConfigureAwait(false);

        CleanupFailed |= !ReferenceEquals(failure, primary);

        if (_exceptionCursorReserved)
        {
            _exceptionCursorReserved = false;

            var beforeRelease = failure;
            failure = GraphReadCleanup.Release(_execution, 1, failure);
            CleanupFailed |= !ReferenceEquals(failure, beforeRelease);
        }

        return failure;
    }

    /// <summary>Attempts every resource and accounting owner without masking a primary failure.</summary>
    private async ValueTask<Exception?> DisposeOwnersAsync(
        Exception? primary
    )
    {
        _exceptionSource = null;
        var failure = primary;
        var beforeSource = failure;
        failure = _ranges.Dispose(failure);
        CleanupFailed |= !ReferenceEquals(failure, beforeSource);
        failure = await CloseExceptionCursorAsync(failure)
            .ConfigureAwait(false);

        if (_hasSegment)
        {
            _segment = default;
            _hasSegment = false;

            var beforeRelease = failure;
            failure = GraphReadCleanup.Release(_execution, 1, failure);
            CleanupFailed |= !ReferenceEquals(failure, beforeRelease);
        }

        return failure;
    }

    /// <summary>Checks demand cancellation and the shared clock without acquiring graph work.</summary>
    private void Checkpoint(
        CancellationToken cancellationToken
    ) => _execution.Checkpoint(cancellationToken);
}
