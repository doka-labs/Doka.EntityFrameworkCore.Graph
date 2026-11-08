namespace Doka.Graph;

/// <summary>Collects optional operation-local numbers in fixed storage, without retaining query data.</summary>
/// <remarks>Recording is trusted and callback-free; invalid measurements never become query failures.</remarks>
internal sealed class GraphExecutionObservations
{
    private const int RoleCount = (int)GraphRetainedRole.Count;
    private const int WorkCount = (int)GraphObservationMetric.Count;
    private const int CapacityCount = (int)GraphObservationStorage.Count;
    private const int NumericCount = (int)GraphObservationNumeric.Count;
    private readonly bool _aggregateScopes;
    private readonly long[] _capacities = new long[CapacityCount * 5];
    private readonly long[] _magnitudes = new long[NumericCount * 2];
    private readonly long[] _peakRoles = new long[RoleCount];
    private readonly long[] _roles = new long[RoleCount * 4];
    private readonly long[] _work = new long[WorkCount];
    private long _acquired;
    private bool _bound;
    private long _captures;
    private bool _closed;
    private GraphObservationInvalidity _invalidity;
    private long _peak;
    private long _peakRoleCellsCopied;
    private long _recordingOperations;
    private long _released;
    private long _retained;
    private long _scopeCount;
    private long _snapshotEntriesCopied;

    /// <summary>Creates fixed recording storage; aggregate mode belongs to one logical diagnostic owner.</summary>
    internal GraphExecutionObservations(
        bool aggregateScopes = false
    )
    {
        _aggregateScopes = aggregateScopes;
    }

    /// <summary>Gets the one collector-owned gate, allocated only when this explicit collector exists.</summary>
    internal Lock Gate { get; } = new();

    /// <summary>Rejects stale ambient contexts after the logical operation has published its final report.</summary>
    internal bool IsOpen => !Volatile.Read(ref _closed);

    /// <summary>Gets fixed long-array elements, excluding headers, scalar fields and runtime lock storage.</summary>
    internal static int FixedLongSlots => RoleCount * 5 + WorkCount + CapacityCount * 5 + NumericCount * 2;

    /// <summary>Gets the exact fixed array count; no event allocates another recording buffer.</summary>
    internal static int FixedArrayCount => 5;

    /// <summary>Binds a root scope; explicit single-scope collectors still diagnose accidental reuse.</summary>
    internal void Bind()
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            if (_bound && !_aggregateScopes)
            {
                _invalidity |= GraphObservationInvalidity.CollectorReused;
            }

            _bound = true;
            Add(ref _scopeCount, 1);
        }
    }

    /// <summary>Records a real successful acquisition while the scope holds Gate around counter and ledger.</summary>
    internal void Acquired(
        long count,
        GraphRetainedRole role,
        long? actualRetained
    )
    {
        if (_closed || count == 0)
        {
            return;
        }

        RecordOperation();

        var offset = RoleOffset(role);
        Add(ref _roles[offset], count);
        Add(ref _roles[offset + 2], count);
        _roles[offset + 1] = Math.Max(_roles[offset + 1], _roles[offset]);
        Add(ref _retained, count);
        Add(ref _acquired, count);

        if (_retained > _peak)
        {
            _peak = _retained;

            for (var index = 0; index < RoleCount; index++)
            {
                _peakRoles[index] = _roles[index * 4];
            }

            Add(ref _peakRoleCellsCopied, RoleCount);
        }

        CheckCounter(actualRetained);
    }

    /// <summary>Records one real successful scalar release inside the same observed counter critical section.</summary>
    internal void Released(
        long count,
        GraphRetainedRole role,
        long? actualRetained
    )
    {
        if (_closed || count == 0)
        {
            return;
        }

        RecordOperation();
        ReleaseRole(count, role);
        Subtract(ref _retained, count, GraphObservationInvalidity.RoleUnderflow);
        Add(ref _released, count);
        CheckCounter(actualRetained);
    }

    /// <summary>Records roles only after the scope has released their single combined real total.</summary>
    internal void ReleasedMany(
        ReadOnlySpan<GraphRetainedRelease> releases,
        long total,
        long? actualRetained
    )
    {
        if (_closed || total == 0)
        {
            return;
        }

        RecordOperation();

        // WHY: Apply each nonzero role release before validating the aggregate retained counter.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < releases.Length; index++)
        {
            if (releases[index].Count != 0)
            {
                ReleaseRole(releases[index].Count, releases[index].Role);
            }
        }

        Subtract(ref _retained, total, GraphObservationInvalidity.RoleUnderflow);
        Add(ref _released, total);
        CheckCounter(actualRetained);
    }

    /// <summary>Adds owner work in its declared count unit; bad input invalidates only measurement.</summary>
    internal void RecordWork(
        GraphObservationMetric metric,
        long amount = 1
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            RecordOperation();

            if (!Identifier((int)metric, WorkCount))
            {
                return;
            }

            Add(ref _work[(int)metric], amount);
        }
    }

    /// <summary>Observes active-owner capacity deltas; growth events and slots are not physical heap bytes.</summary>
    internal void ChangeCapacity(
        GraphObservationStorage storage,
        int oldCapacity,
        int newCapacity
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            RecordOperation();

            if (!Identifier((int)storage, CapacityCount))
            {
                return;
            }

            if (oldCapacity < 0
                || newCapacity < 0)
            {
                _invalidity |= GraphObservationInvalidity.InvalidAmount;

                return;
            }

            var offset = (int)storage * 5;
            var difference = (long)newCapacity - oldCapacity;

            if (difference >= 0)
            {
                Add(ref _capacities[offset], difference);
                Add(ref _capacities[offset + 2], difference);

                if (difference != 0)
                {
                    Add(ref _capacities[offset + 4], 1);
                }
            }
            else
            {
                Subtract(ref _capacities[offset], -difference, GraphObservationInvalidity.CapacityUnderflow);
                Add(ref _capacities[offset + 3], -difference);
            }

            _capacities[offset + 1] = Math.Max(_capacities[offset + 1], _capacities[offset]);
        }
    }

    /// <summary>Observes signed encoding length without an encoding allocation or backing-array claim.</summary>
    internal void ObserveMagnitude(
        GraphObservationNumeric numeric,
        in BigInteger value
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            RecordOperation();

            if (!Identifier((int)numeric, NumericCount))
            {
                return;
            }

            try
            {
                var bytes = value.GetByteCount(isUnsigned: false);
                var offset = (int)numeric * 2;
                Add(ref _magnitudes[offset], 1);
                _magnitudes[offset + 1] = Math.Max(_magnitudes[offset + 1], bytes);
            }
            catch (OverflowException)
            {
                _invalidity |= GraphObservationInvalidity.ArithmeticOverflow;
            }
        }
    }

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

    private void RecordOperation() => Add(ref _recordingOperations, 1);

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

    /// <summary>Separates a role maximum from its value at the first strictly greatest global peak.</summary>
    internal readonly record struct RetainedObservation(
        GraphRetainedRole Role,
        long Current,
        long Peak,
        long Acquired,
        long Released,
        long AtGlobalPeak
    );

    /// <summary>Reports active-owner slots, cumulative additions/withdrawals and positive capacity changes.</summary>
    internal readonly record struct CapacityObservation(
        GraphObservationStorage Storage,
        long Current,
        long Peak,
        long AddedSlots,
        long WithdrawnSlots,
        long Growths
    );

    /// <summary>Reports observations and maximum signed encoding bytes, never deduplicated backing bytes.</summary>
    internal readonly record struct MagnitudeObservation(
        GraphObservationNumeric Numeric,
        long Observations,
        long MaximumSignedBytes
    );

    /// <summary>Owns numeric copies with no reference to its collector, scope, source or graph values.</summary>
    internal sealed class Snapshot
    {
        private readonly CapacityObservation[] _capacities;
        private readonly MagnitudeObservation[] _magnitudes;
        private readonly RetainedObservation[] _roles;
        private readonly long[] _work;

        internal Snapshot(
            RetainedObservation[] roles,
            long[] work,
            CapacityObservation[] capacities,
            MagnitudeObservation[] magnitudes,
            GraphObservationInvalidity invalidity,
            long retained,
            long peak,
            long acquired,
            long released,
            long recordingOperations,
            long captures,
            long peakRoleCellsCopied,
            long snapshotEntriesCopied,
            long scopeCount
        )
        {
            _roles = roles;
            _work = work;
            _capacities = capacities;
            _magnitudes = magnitudes;
            Invalidity = invalidity;
            ObservedRetained = retained;
            ObservedPeak = peak;
            Acquired = acquired;
            Released = released;
            RecordingOperations = recordingOperations;
            CapturedSnapshots = captures;
            PeakRoleCellsCopied = peakRoleCellsCopied;
            SnapshotEntriesCopied = snapshotEntriesCopied;
            ScopeCount = scopeCount;
        }

        internal GraphObservationInvalidity Invalidity { get; }
        internal bool IsValid => Invalidity is GraphObservationInvalidity.None;
        internal long ObservedRetained { get; }
        internal long ObservedPeak { get; }
        internal long Acquired { get; }
        internal long Released { get; }
        internal long RecordingOperations { get; }
        internal long CapturedSnapshots { get; }
        internal long PeakRoleCellsCopied { get; }
        internal long SnapshotEntriesCopied { get; }
        internal long ScopeCount { get; }
        internal ReadOnlySpan<RetainedObservation> Roles => _roles;
        internal ReadOnlySpan<CapacityObservation> Capacities => _capacities;
        internal ReadOnlySpan<MagnitudeObservation> Magnitudes => _magnitudes;

        internal RetainedObservation Role(
            GraphRetainedRole role
        ) => (uint)role < (uint)_roles.Length
            ? _roles[(int)role]
            : default;

        internal CapacityObservation Capacity(
            GraphObservationStorage storage
        ) => (uint)storage < (uint)_capacities.Length
            ? _capacities[(int)storage]
            : default;

        internal MagnitudeObservation Magnitude(
            GraphObservationNumeric numeric
        ) => (uint)numeric < (uint)_magnitudes.Length
            ? _magnitudes[(int)numeric]
            : default;

        internal long Work(
            GraphObservationMetric metric
        ) => (uint)metric < (uint)_work.Length
            ? _work[(int)metric]
            : 0;
    }
}
