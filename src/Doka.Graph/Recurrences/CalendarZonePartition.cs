namespace Doka.Graph;

/// <summary>Owns a finite exact UTC partition and defers unrelated native fault cells.</summary>
internal sealed class CalendarZonePartition : IDisposable
{
    private readonly List<Cell> _cells = [];
    private readonly Builder _cuts;
    private readonly GraphExecutionScope _execution;
    private bool _disposed;

    private CalendarZonePartition(
        GraphExecutionScope execution,
        Builder cuts
    )
    {
        _execution = execution;
        _cuts = cuts;
    }

    /// <summary>Gets the number of actual constant-offset or native-fault cells.</summary>
    internal int Count => _cells.Count;

    /// <summary>Borrows one cell without transferring its accounted owner.</summary>
    internal Cell this[
        int index
    ] => _cells[index];

    /// <summary>Releases operation-owned cells and cut records after success or failure.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var capacity = _execution.Observations is null
            ? 0
            : _cells.Capacity;

        var count = _cells.Count;
        _cells.Clear();
        var failure = GraphReadCleanup.Release(_execution, count, null, GraphRetainedRole.ZoneCell);

        try
        {
            _cells.Capacity = 0;
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        _execution.Observations?.ChangeCapacity(GraphObservationStorage.ZoneCells, capacity, 0);
        failure = GraphReadCleanup.Capture(_cuts, failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Constructs only the requested UTC slab, with every cut and cell reserved first.</summary>
    internal static CalendarZonePartition Create(
        CalendarZoneSnapshot snapshot,
        GraphExecutionScope execution,
        long start,
        long end,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, GraphTickRange.MaximumExclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, end);
        var cuts = new Builder(execution, start, end, cancellationToken);
        var partition = new CalendarZonePartition(execution, cuts);

        try
        {
            cuts.AddBoundary(start);
            cuts.AddBoundary(end);
            Net10CalendarZoneMetadata.AddSelectionCuts(snapshot, cuts);
            cuts.SortDistinct();
            var selectionCutCount = cuts.Count;

            // WHY: Appending exact DST cuts must not enumerate a list while it is being extended.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selectionCutCount - 1; index++)
            {
                execution.Checkpoint(cancellationToken);

                AddDaylightCuts(snapshot, cuts, index);
            }

            cuts.SortDistinct();

            for (var index = 0; index < cuts.Count - 1; index++)
            {
                execution.Checkpoint(cancellationToken);
                partition.AddCell(snapshot, execution, cuts[index], cuts[index + 1]);
            }

            return partition;
        }
        catch (Exception failure)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(partition, failure));

            throw;
        }
    }

    /// <summary>Adds one selection slab's DST cuts, deferring a source fault that also faults natively.</summary>
    private static void AddDaylightCuts(
        CalendarZoneSnapshot snapshot,
        Builder cuts,
        int index
    )
    {
        try
        {
            Net10CalendarZoneMetadata.AddDaylightCuts(snapshot, cuts, cuts[index], cuts[index + 1]);
        }
        catch (Exception failure) when (failure is ArgumentOutOfRangeException
            or OverflowException)
        {
            // WHY: A source expression that faults for this fixed rule/year slab is deferred
            // to the native label of its cell. It must not reject a different valid cell.
            try
            {
                snapshot.Zone.GetUtcOffset(new DateTime(cuts[index], DateTimeKind.Utc));
            }
            catch (Exception native) when (native is ArgumentOutOfRangeException
                or OverflowException)
            {
                return;
            }

            // A symbolic failure with a successful native path is an implementation defect,
            // not evidence that a native fault cell may replace the omitted comparisons.
            throw;
        }
    }

    /// <summary>Labels one constant cell with its native offset or its deferred native failure.</summary>
    private void AddCell(
        CalendarZoneSnapshot snapshot,
        GraphExecutionScope execution,
        long cellStart,
        long cellEnd
    )
    {
        long offset = 0;
        Exception? fault = null;

        try
        {
            // WHY: Symbolic source comparisons prove constancy; native UTC evaluation supplies
            // the label. Local invalid/ambiguous classifiers never participate in this map.
            offset = snapshot.Zone.GetUtcOffset(new DateTime(cellStart, DateTimeKind.Utc))
                .Ticks;
        }
        catch (Exception failure) when (failure is ArgumentOutOfRangeException
            or OverflowException)
        {
            fault = failure;
        }

        execution.Retain(1, GraphRetainedRole.ZoneCell);
        var observations = execution.Observations;
        var capacity = observations is null
            ? 0
            : _cells.Capacity;

        try
        {
            _cells.Add(new Cell(cellStart, cellEnd, offset, fault));
            observations?.RecordWork(GraphObservationMetric.ZoneCellsCreated);

            if (observations is not null)
            {
                var first = new BigInteger(cellStart);
                var last = new BigInteger(cellEnd);
                observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in first);
                observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in last);
            }
        }
        catch (Exception failure)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.ZoneCell));

            throw;
        }
        finally
        {
            observations?.ChangeCapacity(
                GraphObservationStorage.ZoneCells,
                capacity,
                _cells.Capacity);
        }
    }

    /// <summary>Stores a native offset label or the original deferred native failure.</summary>
    internal readonly record struct Cell(
        long Start,
        long End,
        long OffsetTicks,
        Exception? Fault
    )
    {
        /// <summary>Gets the unclamped local image start in the extended tick axis.</summary>
        internal Int128 LocalStart => (Int128)Start + OffsetTicks;

        /// <summary>Gets the unclamped exclusive local image end in the extended tick axis.</summary>
        internal Int128 LocalEnd => (Int128)End + OffsetTicks;
    }

    /// <summary>Collects wide symbolic cut preimages with explicit operation ownership.</summary>
    internal sealed class Builder : IDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly GraphExecutionScope _execution;
        private readonly List<long> _values = [];
        private bool _capacityClosed;

        /// <summary>Creates an empty collector for one finite UTC working interval.</summary>
        internal Builder(
            GraphExecutionScope execution,
            long start,
            long end,
            CancellationToken cancellationToken
        )
        {
            _execution = execution;
            _cancellationToken = cancellationToken;
            Start = start;
            End = end;
        }

        /// <summary>Gets the requested inclusive UTC start.</summary>
        internal long Start { get; }

        /// <summary>Gets the requested exclusive UTC end, admitting M+1.</summary>
        internal long End { get; }

        /// <summary>Gets the current retained cut count, including not-yet-removed duplicates.</summary>
        internal int Count => _values.Count;

        /// <summary>Gets a current cut by index.</summary>
        internal long this[
            int index
        ] => _values[index];

        /// <summary>Releases all retained cuts, retaining no global or per-zone working cache.</summary>
        public void Dispose()
        {
            var capacity = _execution.Observations is null
                ? 0
                : _values.Capacity;

            var count = _values.Count;
            _values.Clear();
            var failure = GraphReadCleanup.Release(_execution, count, null, GraphRetainedRole.ZoneCut);

            try
            {
                // WHY: A disposed owner must drop its capacity buffer as well as its logical count.
                _values.Capacity = 0;
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            if (!_capacityClosed)
            {
                // WHY: Retryable real cleanup may leave storage; active-owner withdrawal is recorded only once.
                _capacityClosed = true;
                _execution.Observations?.ChangeCapacity(GraphObservationStorage.ZoneCuts, capacity, 0);
            }

            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Checks common time and cancellation budgets without charging graph transitions.</summary>
        internal void Checkpoint() => _execution.Checkpoint(_cancellationToken);

        /// <summary>Accepts a wide symbolic cut only inside the requested interval.</summary>
        internal void Add(
            Int128 value
        )
        {
            if (value > Start
                && value < End)
            {
                AddBoundary((long)value);
            }
        }

        /// <summary>Accepts a predicate preimage only inside its affine normalization piece.</summary>
        internal void AddWithin(
            Int128 value,
            long pieceStart,
            long pieceEnd
        )
        {
            if (value >= pieceStart
                && value <= pieceEnd)
            {
                Add(value);
            }
        }

        /// <summary>Reserves the concrete record before list insertion, including interval endpoints.</summary>
        internal void AddBoundary(
            long value
        )
        {
            Checkpoint();
            _execution.Retain(1, GraphRetainedRole.ZoneCut);
            var observations = _execution.Observations;
            var capacity = observations is null
                ? 0
                : _values.Capacity;

            try
            {
                _values.Add(value);

                if (observations is not null)
                {
                    var boundary = new BigInteger(value);
                    observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in boundary);
                }
            }
            catch (Exception failure)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.ZoneCut));

                throw;
            }
            finally
            {
                observations?.ChangeCapacity(GraphObservationStorage.ZoneCuts, capacity, _values.Capacity);
            }
        }

        /// <summary>Sorts in place and releases duplicate cut ownership without an overlapping copy.</summary>
        internal void SortDistinct()
        {
            Checkpoint();
            _execution.Observations?.RecordWork(GraphObservationMetric.ZoneCutsSorted, _values.Count);
            _values.Sort();
            var distinct = 0;

            for (var index = 0; index < _values.Count; index++)
            {
                Checkpoint();

                if (distinct is 0
                    || _values[index] != _values[distinct - 1])
                {
                    _values[distinct++] = _values[index];
                }
            }

            var removed = _values.Count - distinct;
            _values.RemoveRange(distinct, removed);
            _execution.Release(removed, GraphRetainedRole.ZoneCut);
            _execution.Observations?.RecordWork(GraphObservationMetric.ZoneDuplicateCutsRemoved, removed);
        }
    }
}
