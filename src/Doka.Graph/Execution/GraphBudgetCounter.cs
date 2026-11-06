namespace Doka.Graph;

/// <summary>Reserves one optional numeric capacity atomically without wraparound or per-record leases.</summary>
/// <remarks>
/// The containing execution scope owns this mutable value; do not copy a live counter. Concurrent
/// consumers access that same field. An absent bound performs no accounting and reports no measurement.
/// </remarks>
internal struct GraphBudgetCounter
{
    private readonly long? _limit;
    private long _consumed;

    /// <summary>Creates an initially empty bounded counter or an inactive unbounded value.</summary>
    internal GraphBudgetCounter(
        long? limit
    )
    {
        if (limit is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        _limit = limit;
        _consumed = 0;
    }

    /// <summary>Gets an atomic observation, or null when this dimension is deliberately not measured.</summary>
    internal long? Consumed => _limit is null
        ? null
        : Volatile.Read(ref _consumed);

    /// <summary>Observes remaining bounded capacity without reserving it, or null when unmeasured.</summary>
    /// <remarks>A concurrent owner can consume this capacity; actual acquisition remains mandatory.</remarks>
    internal long? Remaining => _limit is { } limit
        ? limit - Volatile.Read(ref _consumed)
        : null;

    /// <summary>Acquires capacity before creating records or examining transitions; failure changes nothing.</summary>
    internal bool TryAcquire(
        long count
    ) => TryAcquire(count, out _);

    /// <summary>Returns the successful CAS count, unaffected by a later independent owner's release.</summary>
    /// <remarks>Failure and unmeasured success return null; bounded zero observes the current count.</remarks>
    internal bool TryAcquire(
        long count,
        out long? resultingCount
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        resultingCount = null;

        if (_limit is not { } limit)
        {
            return true;
        }

        var current = Volatile.Read(ref _consumed);

        if (count == 0)
        {
            resultingCount = current;

            return true;
        }

        while (true)
        {
            // WHY: Adding before checking can wrap at long.MaxValue. A CAS reserves the already
            // validated increase for every concurrent consumer; retries do not examine another edge.
            if (count > limit - current)
            {
                return false;
            }

            var next = current + count;
            var observed = Interlocked.CompareExchange(ref _consumed, next, current);

            if (observed == current)
            {
                resultingCount = next;

                return true;
            }

            current = observed;
        }
    }

    /// <summary>Returns retained capacity after its owner has actually released or handed off the records.</summary>
    /// <remarks>This primitive is not used to refund already examined transition work.</remarks>
    internal void Release(
        long count
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (_limit is null
            || count == 0)
        {
            return;
        }

        var current = Volatile.Read(ref _consumed);

        while (true)
        {
            if (count > current)
            {
                throw new InvalidOperationException("Cannot release more graph records than were retained.");
            }

            var observed = Interlocked.CompareExchange(ref _consumed, current - count, current);

            if (observed == current)
            {
                return;
            }

            current = observed;
        }
    }
}
