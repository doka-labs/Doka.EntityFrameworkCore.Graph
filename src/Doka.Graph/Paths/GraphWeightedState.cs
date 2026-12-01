namespace Doka.Graph;

/// <summary>
/// Owns exact immutable label versions, their actual references and concrete current/frontier records.
/// </summary>
internal sealed partial class GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
    where TExact : struct
    where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
{
    private readonly GraphSearchLabelArena<Label> _arena;
    private readonly GraphExecutionScope _execution;
    private readonly PriorityQueue<int, Priority> _frontier = new(new PriorityComparer());
    private readonly GraphIndexedFrontier<TNodeKey, Priority>? _indexedFrontier;
    private int _active = -1;
    private bool _cleanupFailed;
    private GraphLabelReferenceMap<TNodeKey, Label> _current;
    private bool _disposed;
    private GraphLabelReferenceMap<TNodeKey, Label>? _next;

    /// <summary>Creates empty owners without inventing graph records or a mandatory cost-state copy.</summary>
    internal GraphWeightedState(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer,
        bool indexedFrontier = false
    )
    {
        _execution = execution;
        _arena = new GraphSearchLabelArena<Label>(execution);
        _current = new GraphLabelReferenceMap<TNodeKey, Label>(_arena, comparer);

        if (indexedFrontier)
        {
            _indexedFrontier = new GraphIndexedFrontier<TNodeKey, Priority>(comparer, new PriorityComparer());
        }
    }

    /// <summary>
    /// Gets actual inline label storage independently of BigInteger backing arrays and arena headers.
    /// </summary>
    internal static int LabelPayloadBytes => Unsafe.SizeOf<Label>();

    /// <summary>Gets the actual inline priority storage used by this arithmetic specialization.</summary>
    internal static int PriorityBytes => Unsafe.SizeOf<Priority>();

    /// <summary>Gets completed-round current labels; the next round never mutates this input map.</summary>
    internal IReadOnlyDictionary<TNodeKey, int> Current => _current;

    /// <summary>Gets whether accounting or owner retirement failed independently of its exception type.</summary>
    internal bool CleanupFailed => _cleanupFailed
        || _arena.CleanupFailed
        || _current.CleanupFailed
        || (_next?.CleanupFailed ?? false);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            EndExpansion();
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        while (_frontier.TryDequeue(out var index, out _))
        {
            failure = GraphReadCleanup.Release(_execution, 1, failure);
            failure = _arena.CaptureRelease(index, failure);
        }

        if (_indexedFrontier is { } indexed)
        {
            while (indexed.TryRetire(out var index))
            {
                failure = GraphReadCleanup.Release(_execution, 3, failure);
                failure = _arena.CaptureRelease(index, failure);
            }
        }

        failure = ClearMap(_current, failure);

        if (_next is { } next)
        {
            _next = null;
            failure = ClearMap(next, failure);
        }

        failure = GraphReadCleanup.Capture(_arena, failure);

        if (_execution.Observations is { } observations)
        {
            observations.ChangeCapacity(
                GraphObservationStorage.WeightedFrontier,
                _indexedFrontier?.EntryCapacity ?? _frontier.EnsureCapacity(0),
                0);

            if (_indexedFrontier is { } observedIndexed)
            {
                observations.ChangeCapacity(
                    GraphObservationStorage.WeightedFrontierIndex,
                    observedIndexed.IndexCapacity,
                    0);
            }
        }

        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Gets the immutable node scalar from a live borrowed label.</summary>
    internal TNodeKey Node(
        int index
    ) => Borrow(index)
        .Node!;

    /// <summary>Gets an immutable exact-cost scalar from a live label.</summary>
    internal TExact Cost(
        int index
    ) => Borrow(index)
        .Cost;

    /// <summary>Gets the label's hop count without copying the complete record.</summary>
    internal long Hops(
        int index
    ) => Borrow(index)
        .Hops;

    /// <summary>Gets the stable predecessor index, or minus one at the source.</summary>
    internal int Parent(
        int index
    ) => _arena.Parent(index);

    /// <summary>Gets the original edge identity of a non-source label.</summary>
    internal TEdgeKey Edge(
        int index
    ) => Borrow(index)
        .Edge!;

    /// <summary>Gets the original edge kind of non-source label.</summary>
    internal EdgeKind Kind(
        int index
    ) => Borrow(index)
        .Kind;

    /// <summary>Gets whether the stored traversal opposes the original endpoint order.</summary>
    internal bool IsReversed(
        int index
    ) => Borrow(index)
        .IsReversed;
}
