namespace Doka.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Retains every deferred description and its separately owned queued/active ticket.</summary>
internal sealed class GraphJourneyAgenda<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphExecutionScope _execution;
    private readonly Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>? _fifo;
    private GraphJourneyWork<TNodeKey, TEdgeKey>? _active;
    private BoundaryQueue? _boundary;
    private bool _capacitiesClosed;
    private PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? _ordered;

    internal GraphJourneyAgenda(
        GraphExecutionScope execution,
        bool optimize = true,
        GraphJourneyDiagnostics? diagnostics = null
    )
    {
        _execution = execution;
        _diagnostics = diagnostics;

        if (optimize)
        {
            _ordered = new PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>();
        }
        else
        {
            // WHY: Any/Existence request no time optimum. Round-robin live descriptions must reach
            // deeper routes without enumerating day-ticks of alternative first departures first.
            _fifo = new Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>();
        }
    }

    internal bool CleanupFailed { get; private set; }

    /// <summary>Gets the minimum mathematical pair across every optimizing work category.</summary>
    internal GraphJourneyPriority? Minimum
    {
        get
        {
            GraphJourneyPriority? ordinary = _ordered is { } queue && queue.TryPeek(out _, out var priority)
                ? priority
                : null;

            var boundary = _boundary?.Minimum;

            return ordinary switch
            {
                null => boundary,
                { } left when boundary is not { } right || left.CompareTo(right) <= 0 => ordinary,
                _ => boundary,
            };
        }
    }

    private GraphObservationStorage Storage => _ordered is null
        ? GraphObservationStorage.FairAgenda
        : GraphObservationStorage.OrderedAgenda;

    private int Capacity => _ordered?.EnsureCapacity(0) ?? _fifo!.EnsureCapacity(0);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Exception? failure = null;

        if (_active is { } active)
        {
            _active = null;
            failure = await GraphReadCleanup
                .CaptureAsync(active, failure)
                .ConfigureAwait(false);

            CleanupFailed |= active.CleanupFailed;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.AgendaTicket);
        }

        while (Take() is { } work)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(work, failure)
                .ConfigureAwait(false);

            CleanupFailed |= work.CleanupFailed;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.AgendaTicket);
        }

        // WHY: Queue arrays remain reusable after draining; withdraw their actual active-owner
        // capacity once, independently of the real cleanup that every Dispose invocation still attempts.
        if (!_capacitiesClosed)
        {
            _capacitiesClosed = true;
            _execution.Observations?.ChangeCapacity(Storage, Capacity, 0);

            if (_boundary is { } boundary)
            {
                _execution.Observations?.ChangeCapacity(Storage, boundary.Capacity, 0);
            }
        }

        CleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Rebuilds actual ordered keys while the original heaps retain every ticket until publication.</summary>
    internal void RaiseArrivalFloor(
        BigInteger floor
    )
    {
        var original = _ordered ?? throw new InvalidOperationException("An arrival floor requires an ordered agenda.");
        var originalBoundary = _boundary?.Ordered;
        var copies = (long)original.Count + (originalBoundary?.Count ?? 0);

        if (copies == 0)
        {
            if (_active is { } active
                && active.Priority.Primary < floor)
            {
                active.Priority = active.Priority with { Primary = floor };
            }

            return;
        }

        _execution.Retain(copies + 1L);
        PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? replacement = null;
        PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? replacementBoundary = null;

        try
        {
            replacement = CloneWithArrivalFloor(original, floor);

            if (originalBoundary is not null)
            {
                replacementBoundary = CloneWithArrivalFloor(originalBoundary, floor);
            }

            _execution.Checkpoint();

            foreach (var entry in replacement.UnorderedItems)
            {
                entry.Element.Priority = entry.Priority;
            }

            if (replacementBoundary is not null)
            {
                foreach (var entry in replacementBoundary.UnorderedItems)
                {
                    entry.Element.Priority = entry.Priority;
                }
            }

            if (_active is { } active
                && active.Priority.Primary < floor)
            {
                active.Priority = active.Priority with { Primary = floor };
            }

            _ordered = replacement;
            replacement = null;

            if (replacementBoundary is not null)
            {
                _boundary!.PublishOrdered(replacementBoundary);
                replacementBoundary = null;
            }

            original.Clear();
            originalBoundary?.Clear();
            _execution.Observations?.ChangeCapacity(Storage, original.EnsureCapacity(0), 0);

            if (originalBoundary is not null)
            {
                _execution.Observations?.ChangeCapacity(Storage, originalBoundary.EnsureCapacity(0), 0);
            }
        }
        finally
        {
            DiscardReplacement(replacement);
            DiscardReplacement(replacementBoundary);
            _execution.Release(copies + 1L);
        }
    }

    private PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority> CloneWithArrivalFloor(
        PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority> original,
        BigInteger floor
    )
    {
        var replacement = new PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>(original.Count);
        _execution.Observations?.ChangeCapacity(Storage, 0, replacement.EnsureCapacity(0));

        try
        {
            foreach (var entry in original.UnorderedItems)
            {
                _execution.Checkpoint();
                var priority = entry.Priority.Primary < floor
                    ? entry.Priority with { Primary = floor }
                    : entry.Priority;

                replacement.Enqueue(entry.Element, priority);
            }

            return replacement;
        }
        catch
        {
            DiscardReplacement(replacement);

            throw;
        }
    }

    private void DiscardReplacement(
        PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? replacement
    )
    {
        if (replacement is null)
        {
            return;
        }

        replacement.Clear();
        _execution.Observations?.ChangeCapacity(Storage, replacement.EnsureCapacity(0), 0);
    }

    private void Enqueue(
        GraphJourneyWork<TNodeKey, TEdgeKey> work
    )
    {
        var observations = _execution.Observations;

        if (work.IsBoundaryWork)
        {
            if (_boundary is null)
            {
                _boundary = new BoundaryQueue(_ordered is not null);

                if (_diagnostics is not null)
                {
                    _diagnostics.BoundaryQueuesCreated++;
                }
            }

            var before = observations is null
                ? 0
                : _boundary.Capacity;

            try
            {
                _boundary.Enqueue(work);
            }
            finally
            {
                observations?.ChangeCapacity(Storage, before, _boundary.Capacity);
            }
        }
        else
        {
            var before = observations is null
                ? 0
                : Capacity;

            try
            {
                if (_fifo is { } fifo)
                {
                    fifo.Enqueue(work);
                }
                else
                {
                    _ordered!.Enqueue(work, work.Priority);
                }
            }
            finally
            {
                observations?.ChangeCapacity(Storage, before, Capacity);
            }
        }
    }

    private GraphJourneyWork<TNodeKey, TEdgeKey>? Take()
    {
        if (_fifo is { } fifo)
        {
            // WHY: An unoptimized positive proof needs no wide classification while ordinary work can succeed.
            return fifo.TryDequeue(out var next)
                ? next
                : _boundary?.Take();
        }

        var hasOrdinary = _ordered!.TryPeek(out _, out var ordinary);
        var boundary = _boundary?.Minimum;

        if (hasOrdinary && (boundary is not { } other || ordinary.CompareTo(other) <= 0))
        {
            _ordered!.TryDequeue(out var first, out _);

            return first;
        }

        return _boundary?.Take();
    }

    internal void Add(
        GraphJourneyWork<TNodeKey, TEdgeKey> work
    )
    {
        _execution.Retain(1, GraphRetainedRole.AgendaTicket);

        try
        {
            Enqueue(work);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary, GraphRetainedRole.AgendaTicket));

            throw;
        }
    }

    internal GraphJourneyWork<TNodeKey, TEdgeKey>? Pop()
    {
        if (_active is not null)
        {
            throw new InvalidOperationException("The previous journey agenda ticket is still active.");
        }

        var value = Take();
        _active = value;

        return value;
    }

    /// <summary>Transfers the same active ticket back to the queue without reserving a duplicate record.</summary>
    internal void Requeue()
    {
        var work = _active ?? throw new InvalidOperationException("No journey work ticket is active.");
        Enqueue(work);
        _active = null;
    }

    internal async ValueTask CompleteAsync()
    {
        var work = _active ?? throw new InvalidOperationException("No journey work ticket is active.");
        _active = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(work, null)
            .ConfigureAwait(false);

        failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.AgendaTicket);
        CleanupFailed |= failure is not null || work.CleanupFailed;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Keeps optional boundary storage out of ordinary heap entries and ordinary FIFO rotation.</summary>
    private sealed class BoundaryQueue
    {
        private readonly Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>? _fifo;

        internal BoundaryQueue(
            bool optimize
        )
        {
            if (optimize)
            {
                Ordered = new PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>();
            }
            else
            {
                _fifo = new Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>();
            }
        }

        internal int Capacity => Ordered?.EnsureCapacity(0) ?? _fifo!.EnsureCapacity(0);

        internal PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? Ordered
        {
            get;
            private set;
        }

        internal GraphJourneyPriority? Minimum => Ordered is { } queue && queue.TryPeek(out _, out var priority)
            ? priority
            : null;

        internal void PublishOrdered(
            PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority> replacement
        ) => Ordered = replacement;

        internal void Enqueue(
            GraphJourneyWork<TNodeKey, TEdgeKey> work
        )
        {
            if (_fifo is { } fifo)
            {
                fifo.Enqueue(work);
            }
            else
            {
                Ordered!.Enqueue(work, work.Priority);
            }
        }

        internal GraphJourneyWork<TNodeKey, TEdgeKey>? Take()
        {
            return _fifo switch
            {
                { } fifo when fifo.TryDequeue(out var next) => next,
                not null => null,
                _ when Ordered!.TryDequeue(out var first, out _) => first,
                _ => null,
            };
        }
    }
}

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one deferred semantic description and a committed parent alias.</summary>
internal abstract class GraphJourneyWork<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    protected readonly GraphExecutionScope Execution;
    protected readonly GraphJourneyStateStore<TNodeKey, TEdgeKey> State;
    private readonly GraphRetainedRole _role;
    private bool _disposed;

    protected GraphJourneyWork(
        GraphExecutionScope execution,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int parent,
        GraphJourneyPriority priority,
        GraphRetainedRole role = GraphRetainedRole.TemporalContinuation
    )
    {
        execution.Retain(1, role);

        try
        {
            state.AddReference(parent);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 1, primary, role));

            throw;
        }

        _role = role;
        Execution = execution;
        State = state;
        Parent = parent;
        Priority = priority;
    }

    internal int Parent { get; }

    /// <summary>Gets or updates the queued mathematical key; explicit collection observes its width.</summary>
    internal GraphJourneyPriority Priority
    {
        get;
        set
        {
            field = value;
            Execution.Observations?.ObserveMagnitude(GraphObservationNumeric.PriorityPrimary, value.Primary);
        }
    }

    /// <summary>Identifies negative-only proof work; ordinary work wins equal full pairs.</summary>
    internal virtual bool IsBoundaryWork => false;

    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Execution.Observations?.RecordWork(GraphObservationMetric.WorkCleanups);
        Exception? failure;
        try
        {
            failure = await CloseAsync(null)
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = State.CaptureRelease(Parent, failure);
        failure = GraphReadCleanup.Release(Execution, 1, failure, _role);
        CleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    protected virtual ValueTask<Exception?> CloseAsync(
        Exception? primary
    ) => ValueTask.FromResult(primary);

    protected void NoteCleanupFailure(
        bool failed
    ) => CleanupFailed |= failed;
}
