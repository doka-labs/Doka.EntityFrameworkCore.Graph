namespace Doka.Graph;

/// <summary>Collects optional operation-local numbers in fixed storage, without retaining query data.</summary>
/// <remarks>Recording is trusted and callback-free; invalid measurements never become query failures.</remarks>
internal sealed partial class GraphExecutionObservations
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

    private void RecordOperation() => Add(ref _recordingOperations, 1);

    /// <summary>Separates a role maximum from its value at the first strictly greatest global peak.</summary>
    internal readonly record struct RetainedObservation(
        GraphRetainedRole Role,
        long Current,
        long Peak,
        long Acquired,
        long Released,
        long AtGlobalPeak
    );
}
