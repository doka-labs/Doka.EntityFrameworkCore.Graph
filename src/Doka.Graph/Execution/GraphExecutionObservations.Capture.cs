namespace Doka.Graph;

internal sealed partial class GraphExecutionObservations
{
    /// <summary>Marks diagnostic inconsistency without throwing, retaining payloads or changing budget state.</summary>
    internal void Invalidate(
        GraphObservationInvalidity reason
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            _invalidity |= reason;
        }
    }

    /// <summary>Freezes one logical owner's report after all native and search cleanup has completed.</summary>
    internal Snapshot CloseAndCapture()
    {
        lock (Gate)
        {
            Volatile.Write(ref _closed, true);

            return Capture();
        }
    }

    /// <summary>Copies an immutable data-only report explicitly, outside the hot recording path.</summary>
    internal Snapshot Capture()
    {
        lock (Gate)
        {
            ValidateIdentities();
            Add(ref _captures, 1);
            Add(ref _snapshotEntriesCopied, RoleCount + WorkCount + CapacityCount + NumericCount);

            var roles = new RetainedObservation[RoleCount];
            var capacities = new CapacityObservation[CapacityCount];
            var magnitudes = new MagnitudeObservation[NumericCount];

            for (var index = 0; index < roles.Length; index++)
            {
                var offset = index * 4;
                roles[index] = new RetainedObservation(
                    (GraphRetainedRole)index,
                    _roles[offset],
                    _roles[offset + 1],
                    _roles[offset + 2],
                    _roles[offset + 3],
                    _peakRoles[index]);
            }

            for (var index = 0; index < capacities.Length; index++)
            {
                var offset = index * 5;
                capacities[index] = new CapacityObservation(
                    (GraphObservationStorage)index,
                    _capacities[offset],
                    _capacities[offset + 1],
                    _capacities[offset + 2],
                    _capacities[offset + 3],
                    _capacities[offset + 4]);
            }

            for (var index = 0; index < magnitudes.Length; index++)
            {
                var offset = index * 2;
                magnitudes[index] = new MagnitudeObservation(
                    (GraphObservationNumeric)index,
                    _magnitudes[offset],
                    _magnitudes[offset + 1]);
            }

            return new Snapshot(
                roles,
                (long[])_work.Clone(),
                capacities,
                magnitudes,
                _invalidity,
                _retained,
                _peak,
                _acquired,
                _released,
                _recordingOperations,
                _captures,
                _peakRoleCellsCopied,
                _snapshotEntriesCopied,
                _scopeCount);
        }
    }

    private int RoleOffset(
        GraphRetainedRole role
    ) => Identifier((int)role, RoleCount)
        ? (int)role * 4
        : 0;

    private bool Identifier(
        int index,
        int length
    )
    {
        if ((uint)index < (uint)length)
        {
            return true;
        }

        _invalidity |= GraphObservationInvalidity.InvalidIdentifier;

        return false;
    }

    private void ReleaseRole(
        long count,
        GraphRetainedRole role
    )
    {
        var offset = RoleOffset(role);
        Subtract(ref _roles[offset], count, GraphObservationInvalidity.RoleUnderflow);
        Add(ref _roles[offset + 3], count);
    }

    private void CheckCounter(
        long? actual
    )
    {
        // WHY: Independent budget scopes retain separate counters. Their combined diagnostic
        // ledger is checked through role/acquisition identities, not against one scope's count.
        if (!_aggregateScopes
            && actual is { } count
            && count != _retained)
        {
            _invalidity |= GraphObservationInvalidity.CounterMismatch;
        }
    }

    private void Add(
        ref long value,
        long amount
    )
    {
        if (amount < 0)
        {
            _invalidity |= GraphObservationInvalidity.InvalidAmount;
        }
        else if (amount > long.MaxValue - value)
        {
            _invalidity |= GraphObservationInvalidity.ArithmeticOverflow;
        }
        else
        {
            value += amount;
        }
    }

    private void Subtract(
        ref long value,
        long amount,
        GraphObservationInvalidity underflow
    )
    {
        if (amount < 0)
        {
            _invalidity |= GraphObservationInvalidity.InvalidAmount;
        }
        else if (amount > value)
        {
            _invalidity |= underflow;
        }
        else
        {
            value -= amount;
        }
    }

    private void ValidateIdentities()
    {
        Int128 current = 0;
        Int128 peak = 0;

        for (var index = 0; index < RoleCount; index++)
        {
            var offset = index * 4;
            current += _roles[offset];
            peak += _peakRoles[index];

            if ((Int128)_roles[offset + 2] - _roles[offset + 3] != _roles[offset])
            {
                _invalidity |= GraphObservationInvalidity.IdentityMismatch;
            }
        }

        if (current != _retained
            || peak != _peak
            || (Int128)_acquired - _released != _retained)
        {
            _invalidity |= GraphObservationInvalidity.IdentityMismatch;
        }
    }
}
