namespace Doka.Graph;

/// <summary>Inverts the actual UTC map and proves connected missing-image components.</summary>
internal sealed class CalendarClockMap
{
    private readonly GraphExecutionScope _execution;
    private readonly CalendarZoneSnapshot _snapshot;

    /// <summary>Binds immutable zone metadata to one operation's budgets and working ownership.</summary>
    internal CalendarClockMap(
        CalendarZoneSnapshot snapshot,
        GraphExecutionScope execution
    )
    {
        _snapshot = snapshot;
        _execution = execution;
    }

    /// <summary>Enumerates exact affine inverse candidates and validates each by native UTC offset.</summary>
    internal CalendarClockCandidates Invert(
        long localTicks,
        CancellationToken cancellationToken
    )
    {
        _execution.Observations?.RecordWork(GraphObservationMetric.ClockInversions);
        CalendarClockCandidates result = default;
        Exception? nativeFailure = null;
        var ownsNativeFailure = false;

        try
        {
            var offsets = _snapshot.Offsets;

            // WHY: Every native result is one raw coefficient. Direct inversion avoids constructing
            // partition records for the overwhelmingly common unique clock value.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < offsets.Length; index++)
            {
                _execution.Checkpoint(cancellationToken);
                _execution.Observations?.RecordWork(GraphObservationMetric.ClockCoefficientProbes);
                var utc = (Int128)localTicks - offsets[index];

                if (utc < 0
                    || utc >= GraphTickRange.MaximumExclusive)
                {
                    continue;
                }

                long actual;

                try
                {
                    actual = _snapshot.Zone.GetUtcOffset(new DateTime((long)utc, DateTimeKind.Utc))
                        .Ticks;
                }
                catch (Exception failure) when (failure is ArgumentOutOfRangeException
                    or OverflowException)
                {
                    // WHY: A real inverse requires a successful native UTC evaluation. An unrelated
                    // fault cell has no successful image and cannot invalidate an already-real inverse.
                    // Keep one original diagnostic for the no-inverse path, never a fabricated label.
                    if (result.Count is 0
                        && nativeFailure is null)
                    {
                        _execution.Retain(1, GraphRetainedRole.ClockCandidate);
                        nativeFailure = failure;
                        ownsNativeFailure = true;
                    }

                    continue;
                }

                if (actual == offsets[index])
                {
                    if (ownsNativeFailure)
                    {
                        // WHY: The now-irrelevant diagnostic relinquishes its slot before the real
                        // inverse acquires one; capacity one need not cover two sequential owners.
                        nativeFailure = null;
                        ownsNativeFailure = false;
                        _execution.Release(1, GraphRetainedRole.ClockCandidate);
                    }

                    result.Add(_execution, (long)utc);
                }
            }

            if (result.Count is 0)
            {
                GraphReadCleanup.Throw(nativeFailure);
            }

            return result;
        }
        catch (Exception failure)
        {
            var primary = ownsNativeFailure
                ? GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.ClockCandidate)
                : failure;

            GraphReadCleanup.Throw(result.Release(primary));

            throw;
        }
    }

    /// <summary>Finds both true boundaries of the connected empty local-image component.</summary>
    internal (Int128 Start, Int128 End) FindGap(
        long localTicks,
        CancellationToken cancellationToken
    )
    {
        var minimum = _snapshot.MinimumOffsetTicks;
        var maximum = _snapshot.MaximumOffsetTicks;
        var width = (Int128)maximum - minimum;
        var localStart = localTicks - width;
        var localEnd = localTicks + width + 1;
        var utcStart = (long)Int128.Clamp(localStart - maximum, 0, GraphTickRange.MaximumExclusive);
        var utcEnd = (long)Int128.Clamp(localEnd - minimum, 0, GraphTickRange.MaximumExclusive);

        if (utcStart >= utcEnd)
        {
            throw RangeFailure();
        }

        // WHY: If representable, uL=x-maxOffset maps <=x, and uR=x-minOffset maps >=x;
        // their images lie within x+/-W, W=maxOffset-minOffset. If uL<0, every existing left
        // image lies >=minOffset>x-W; if uR>M every right image lies <=M+maxOffset<x+W.
        // If uL>M no right image exists; if uR<0 no left image exists, so a two-sided gap is
        // impossible. Thus, both ends of a real two-sided gap lie in [x-W,x+W+1). The +1
        // preserves discrete exclusive ends. Artificial working-slab starts have images <=x-W
        // and artificial slab ends have images >=x+W+1, so they cannot fabricate relevant ends.
        // Actual UTC0/M+1 endpoints remain genuine boundaries; missing sides are range failures.
        CalendarZonePartition? partition = null;
        Exception? primary = null;
        (Int128 Start, Int128 End) gap = default;

        try
        {
            partition = CalendarZonePartition.Create(_snapshot, _execution, utcStart, utcEnd, cancellationToken);
            var (left, right) = NearestImages(partition, localTicks, cancellationToken);
            RequireNoRelevantFault(partition, left, right, cancellationToken);

            if (left is null
                || right is null
                || left > localTicks
                || right <= localTicks)
            {
                throw RangeFailure();
            }

            gap = (left.Value, right.Value);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        GraphReadCleanup.Throw(GraphReadCleanup.Capture(partition, primary));

        return gap;
    }

    /// <summary>Finds the nearest valid local image ends on both sides of the local value.</summary>
    private (Int128? Left, Int128? Right) NearestImages(
        CalendarZonePartition partition,
        long localTicks,
        CancellationToken cancellationToken
    )
    {
        Int128? left = null;
        Int128? right = null;

        for (var index = 0; index < partition.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cell = partition[index];

            if (cell.Fault is not null)
            {
                continue;
            }

            if (cell.LocalEnd <= localTicks
                && (left is null || cell.LocalEnd > left.Value))
            {
                left = cell.LocalEnd;
            }

            if (cell.LocalStart > localTicks
                && (right is null || cell.LocalStart < right.Value))
            {
                right = cell.LocalStart;
            }
        }

        return (left, right);
    }

    /// <summary>Rethrows a faulted cell whose exact image could reach into the candidate gap.</summary>
    private void RequireNoRelevantFault(
        CalendarZonePartition partition,
        Int128? left,
        Int128? right,
        CancellationToken cancellationToken
    )
    {
        // WHY: Only an exact possible coefficient image can affect the component being proved.
        // A continuous min/max envelope would falsely fill the holes between sparse coefficients.
        for (var index = 0; index < partition.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cell = partition[index];

            if (cell.Fault is null)
            {
                continue;
            }

            var offsets = _snapshot.Offsets;

            // WHY: Probe each exact coefficient image before deciding whether this cell's fault is relevant.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var offsetIndex = 0; offsetIndex < offsets.Length; offsetIndex++)
            {
                _execution.Checkpoint(cancellationToken);
                var offset = offsets[offsetIndex];

                if ((left is null || (Int128)cell.End + offset > left.Value)
                    && (right is null || (Int128)cell.Start + offset < right.Value))
                {
                    GraphReadCleanup.Throw(cell.Fault);
                }
            }
        }
    }

    private static GraphRecurrenceException RangeFailure() => new(
        GraphRecurrenceFailureReason.ClockRange,
        "The local clock value has no two-sided representable UTC clock-map gap.",
        "local");
}
