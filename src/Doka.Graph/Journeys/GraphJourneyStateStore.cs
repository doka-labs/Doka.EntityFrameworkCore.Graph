namespace Doka.Graph;

/// <summary>Owns exact future-equivalence lookup and optional dominance membership using the shared arena.</summary>
internal sealed partial class GraphJourneyStateStore<TNodeKey, TEdgeKey> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphSearchLabelArena<GraphJourneyWitness<TNodeKey, TEdgeKey>> _arena;
    private readonly GraphLabelReferenceMap<Key, GraphJourneyWitness<TNodeKey, TEdgeKey>> _current;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly Dictionary<TNodeKey, List<int>> _dominance;
    private readonly GraphExecutionScope _execution;
    private readonly GraphJourneyReduction _reductions;
    private readonly GraphJourneyRequest _request;
    private readonly bool _translation;
    private bool _cleanupFailed;
    private bool _disposed;

    internal GraphJourneyStateStore(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer,
        GraphJourneyRequest request,
        GraphJourneyReduction reductions,
        bool translation,
        GraphJourneyDiagnostics? diagnostics
    )
    {
        _execution = execution;
        _request = request;
        _reductions = reductions;
        _translation = translation;
        _diagnostics = diagnostics;
        _arena = new GraphSearchLabelArena<GraphJourneyWitness<TNodeKey, TEdgeKey>>(execution);
        _current = new GraphLabelReferenceMap<Key, GraphJourneyWitness<TNodeKey, TEdgeKey>>(
            _arena,
            new KeyComparer(comparer));

        _dominance = new Dictionary<TNodeKey, List<int>>(comparer);
    }

    /// <summary>Gets retirement failure independently of its exception type.</summary>
    internal bool CleanupFailed => _cleanupFailed || _arena.CleanupFailed || _current.CleanupFailed;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        foreach (var entries in _dominance.Values)
        {
            // WHY: Retire every indexed dominance alias before clearing its bucket and releasing bucket ownership.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < entries.Count; index++)
            {
                failure = _arena.CaptureRelease(entries[index], failure);
            }

            var count = entries.Count;
            entries.Clear();
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.DominanceEntries, entries.Capacity, 0);
            failure = GraphReadCleanup.ReleaseMany(
                _execution,
                [
                    new GraphRetainedRelease(count, GraphRetainedRole.DominanceEntry),
                    new GraphRetainedRelease(1, GraphRetainedRole.DominanceBucket),
                ],
                failure);
        }

        _execution.Observations?.ChangeCapacity(
            GraphObservationStorage.DominanceBuckets,
            _dominance.EnsureCapacity(0),
            0);

        _dominance.Clear();
        failure = GraphReadCleanup.Capture(_current, failure);
        failure = GraphReadCleanup.Capture(_arena, failure);
        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Borrows one live immutable payload synchronously, never across growth or asynchronous IO.</summary>
    internal ref readonly GraphJourneyWitness<TNodeKey, TEdgeKey> Borrow(
        int index
    ) => ref _arena.Borrow(index);

    /// <summary>Gets the stable predecessor retained by this live payload's shared arena owner.</summary>
    internal int Parent(
        int index
    ) => _arena.Parent(index);

    /// <summary>Acquires an alias without disguising a separate agenda or dominance record.</summary>
    internal void AddReference(
        int index
    ) => _arena.AddReference(index);

    /// <summary>Releases an actual alias while preserving its primary and cleanup exceptions.</summary>
    internal Exception? CaptureRelease(
        int index,
        Exception? primary
    ) => _arena.CaptureRelease(index, primary);

    /// <summary>Creates the distinct not-yet-departed condition without publishing an ordinary arrival key.</summary>
    internal int Initial(
        GraphJourneyNodeFacts<TNodeKey> node
    )
    {
        var reservation = _arena.Reserve();

        try
        {
            return _arena.Commit(
                in reservation,
                new GraphJourneyWitness<TNodeKey, TEdgeKey>(
                    node,
                    _request.ReferenceTimeUtc.Ticks,
                    _request.ReferenceTimeUtc.Ticks,
                    0,
                    0,
                    default!,
                    default,
                    false,
                    _request.ReferenceTimeUtc.Ticks,
                    true,
                    default));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(_arena.Cancel(in reservation, primary));

            throw;
        }
    }
}
