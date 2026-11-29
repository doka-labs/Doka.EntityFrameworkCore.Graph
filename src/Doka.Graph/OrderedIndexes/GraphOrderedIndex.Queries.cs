namespace Doka.Graph;

public sealed partial class GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    /// <summary>Compares captured range endpoints under the enclosing operation's work ledger.</summary>
    internal int CompareKeys(
        TSortKey lower,
        TSortKey upper,
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        scope.Checkpoint(cancellationToken);
        scope.AcquireTransition();

        return _keyComparer.Compare(lower, upper);
    }

    /// <summary>Gets the first entry of the complete qualified order.</summary>
    /// <param name="entry">The entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the index is nonempty.</returns>
    public bool TryMinimum(
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TryMinimum(new GraphExecutionScope(new GraphQueryOptions(), cancellationToken), cancellationToken, out entry);

    /// <summary>Gets the last entry of the complete qualified order.</summary>
    /// <param name="entry">The entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the index is nonempty.</returns>
    public bool TryMaximum(
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TryMaximum(new GraphExecutionScope(new GraphQueryOptions(), cancellationToken), cancellationToken, out entry);

    /// <summary>Gets the immediately preceding node, including ties resolved by node order.</summary>
    /// <param name="reference">The indexed node whose predecessor is requested.</param>
    /// <param name="entry">The preceding entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the indexed reference has a predecessor.</returns>
    /// <exception cref="KeyNotFoundException">The required reference is absent.</exception>
    public bool TryPredecessor(
        NodeReference<TGraphKey, TNodeKey> reference,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TryPredecessor(
        reference,
        new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
        cancellationToken,
        out entry);

    /// <summary>Gets the immediately following node, including ties resolved by node order.</summary>
    /// <param name="reference">The indexed node whose successor is requested.</param>
    /// <param name="entry">The following entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the indexed reference has a successor.</returns>
    /// <exception cref="KeyNotFoundException">The required reference is absent.</exception>
    public bool TrySuccessor(
        NodeReference<TGraphKey, TNodeKey> reference,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TrySuccessor(
        reference,
        new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
        cancellationToken,
        out entry);

    /// <summary>Gets the first entry whose key is greater than or equal to the supplied key.</summary>
    /// <param name="sortKey">The key in the configured key order.</param>
    /// <param name="entry">The boundary entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the lower bound exists.</returns>
    public bool TryLowerBound(
        TSortKey sortKey,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TryLowerBound(
        sortKey,
        new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
        cancellationToken,
        out entry);

    /// <summary>Gets the first entry whose key is strictly greater than the supplied key.</summary>
    /// <param name="sortKey">The key in the configured key order.</param>
    /// <param name="entry">The boundary entry only when found.</param>
    /// <param name="cancellationToken">Cancels navigation.</param>
    /// <returns>Whether the upper bound exists.</returns>
    public bool TryUpperBound(
        TSortKey sortKey,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    ) => TryUpperBound(
        sortKey,
        new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
        cancellationToken,
        out entry);

    /// <summary>Reads the minimum under the enclosing operation's execution ledger.</summary>
    internal bool TryMinimum(
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => First(Enumerate(false, scope, cancellationToken), out entry);

    /// <summary>Reads the maximum under the enclosing operation's execution ledger.</summary>
    internal bool TryMaximum(
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => First(Enumerate(true, scope, cancellationToken), out entry);

    /// <summary>Seeks a predecessor under the enclosing operation's execution ledger.</summary>
    internal bool TryPredecessor(
        NodeReference<TGraphKey, TNodeKey> reference,
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => Neighbor(reference, true, scope, cancellationToken, out entry);

    /// <summary>Seeks a successor under the enclosing operation's execution ledger.</summary>
    internal bool TrySuccessor(
        NodeReference<TGraphKey, TNodeKey> reference,
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => Neighbor(reference, false, scope, cancellationToken, out entry);

    /// <summary>Seeks an inclusive lower bound under the enclosing operation's execution ledger.</summary>
    internal bool TryLowerBound(
        TSortKey key,
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => First(
        ReadRange(FencePosition(key, -1), new Position(default, 2), false, null, scope, cancellationToken),
        out entry);

    /// <summary>Seeks an exclusive upper bound under the enclosing operation's execution ledger.</summary>
    internal bool TryUpperBound(
        TSortKey key,
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    ) => First(
        ReadRange(FencePosition(key, 1), new Position(default, 2), false, null, scope, cancellationToken),
        out entry);

    private bool Neighbor(
        NodeReference<TGraphKey, TNodeKey> reference,
        bool preceding,
        GraphExecutionScope scope,
        CancellationToken cancellationToken,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    )
    {
        scope.Checkpoint(cancellationToken);
        ValidateReference(reference);

        if (!_references.TryGetValue(reference, out var position))
        {
            throw new KeyNotFoundException("The required node reference is not indexed.");
        }

        var lower = preceding
            ? new Position(default, -2)
            : position;

        var upper = preceding
            ? position
            : new Position(default, 2);

        using var iterator = ReadRange(lower, upper, preceding, null, scope, cancellationToken)
            .GetEnumerator();

        iterator.MoveNext();
        var found = iterator.MoveNext();
        entry = found
            ? iterator.Current
            : default;

        return found;
    }

    private static bool First(
        IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> rows,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry
    )
    {
        using var iterator = rows.GetEnumerator();
        var found = iterator.MoveNext();
        entry = found
            ? iterator.Current
            : default;

        return found;
    }

    /// <summary>Streams every node whose sort key compares equal, in unique node order.</summary>
    /// <param name="sortKey">The qualified key to find.</param>
    /// <param name="cancellationToken">Cancels execution and subsequent enumeration demand.</param>
    /// <param name="options">The resolved query limits.</param>
    /// <returns>A deferred fail-fast enumeration over this owner.</returns>
    public IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Find(
        TSortKey sortKey,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => Range(
        sortKey,
        true,
        sortKey,
        true,
        false,
        options,
        cancellationToken);

    /// <summary>Streams a key range without materializing the complete result or excluding duplicate keys.</summary>
    /// <param name="lowerKey">The lower key in configured order.</param>
    /// <param name="lowerInclusive">Whether entries equal to the lower key participate.</param>
    /// <param name="upperKey">The upper key in configured order.</param>
    /// <param name="upperInclusive">Whether entries equal to the upper key participate.</param>
    /// <param name="reverse">Whether output follows the reverse total order.</param>
    /// <param name="cancellationToken">Cancels execution and subsequent enumeration demand.</param>
    /// <param name="options">The resolved query limits.</param>
    /// <returns>A deferred fail-fast enumeration over this owner.</returns>
    public IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Range(
        TSortKey lowerKey,
        bool lowerInclusive,
        TSortKey upperKey,
        bool upperInclusive,
        bool reverse,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        return CreateRange(
            lowerKey,
            lowerInclusive,
            upperKey,
            upperInclusive,
            reverse,
            options,
            null,
            cancellationToken);
    }

    /// <summary>Streams all entries in forward or reverse total order.</summary>
    /// <param name="reverse">Whether output follows reverse order.</param>
    /// <param name="cancellationToken">Cancels execution and subsequent enumeration demand.</param>
    /// <param name="options">The resolved query limits.</param>
    /// <returns>A deferred fail-fast enumeration over this owner.</returns>
    public IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Enumerate(
        bool reverse,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        return ReadRange(
            new Position(default, -2),
            new Position(default, 2),
            reverse,
            options,
            null,
            cancellationToken);
    }

    /// <summary>Streams all entries under the enclosing operation's existing resource ledger.</summary>
    internal IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Enumerate(
        bool reverse,
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);

        return ReadRange(
            new Position(default, -2),
            new Position(default, 2),
            reverse,
            null,
            scope,
            cancellationToken);
    }

    /// <summary>Finds equal keys under the enclosing operation's existing resource ledger.</summary>
    internal IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Find(
        TSortKey sortKey,
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    ) => Range(
        sortKey,
        true,
        sortKey,
        true,
        false,
        scope,
        cancellationToken);

    /// <summary>Streams a key range under the enclosing operation's existing resource ledger.</summary>
    internal IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Range(
        TSortKey lowerKey,
        bool lowerInclusive,
        TSortKey upperKey,
        bool upperInclusive,
        bool reverse,
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);

        return CreateRange(
            lowerKey,
            lowerInclusive,
            upperKey,
            upperInclusive,
            reverse,
            null,
            scope,
            cancellationToken);
    }

    private IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> CreateRange(
        TSortKey lowerKey,
        bool lowerInclusive,
        TSortKey upperKey,
        bool upperInclusive,
        bool reverse,
        GraphQueryOptions? options,
        GraphExecutionScope? scope,
        CancellationToken cancellationToken
    )
    {
        var keyOrder = _keyComparer.Compare(lowerKey, upperKey);

        if (keyOrder > 0)
        {
            throw new ArgumentException("The lower key follows the upper key in the configured order.");
        }

        // WHY: Opposite fences represent an intentionally empty equal-key range with an excluded endpoint.
        if (keyOrder is 0
            && (!lowerInclusive || !upperInclusive))
        {
            return ReadEmpty(options, scope, cancellationToken);
        }

        var lower = FencePosition(
            lowerKey,
            lowerInclusive
                ? (sbyte)-1
                : (sbyte)1);

        var upper = FencePosition(
            upperKey,
            upperInclusive
                ? (sbyte)1
                : (sbyte)-1);

        return ReadRange(lower, upper, reverse, options, scope, cancellationToken);
    }

    private static Position FencePosition(
        TSortKey key,
        sbyte fence
    ) => new(new GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>(key), fence);

    private IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadRange(
        Position lower,
        Position upper,
        bool reverse,
        GraphQueryOptions? options,
        GraphExecutionScope? sharedScope,
        CancellationToken cancellationToken
    )
    {
        var scope = sharedScope
            ?? new GraphExecutionScope(
                options ?? throw new InvalidOperationException("An ordered read requires execution limits or a scope."),
                cancellationToken);

        var version = _version;
        long traversalSlots = 0;
        scope.Retain(1, GraphRetainedRole.SourceCursor);

        try
        {
            // WHY: Reserve the RB-height bound for traversal scratch before opening the bounded cursor.
            var capacity = 2L * BitOperations.Log2((uint)Count + 1);
            scope.Retain(capacity, GraphRetainedRole.Scratch);
            traversalSlots = capacity;
            var view = OpenRange(lower, upper, scope);
            using var iterator = OpenIterator(view, reverse, scope);

            while (true)
            {
                scope.Checkpoint(cancellationToken);

                if (version != _version)
                {
                    throw new InvalidOperationException("The index changed while its results were being enumerated.");
                }

                if (!MoveNext(iterator, scope))
                {
                    yield break;
                }

                scope.AcquireTransition();

                yield return iterator.Current.Entry;
            }
        }
        finally
        {
            scope.Release(traversalSlots, GraphRetainedRole.Scratch);
            scope.Release(1, GraphRetainedRole.SourceCursor);
        }
    }

    private SortedSet<Position> OpenRange(
        Position lower,
        Position upper,
        GraphExecutionScope scope
    )
    {
        var previous = _positions.Scope;
        _positions.Scope = scope;

        try
        {
            // WHY: Charge RB navigation itself, not just returned rows, while retaining no scope across consumer code.
            return _ordered.GetViewBetween(lower, upper);
        }
        finally
        {
            _positions.Scope = previous;
        }
    }

    private bool MoveNext(
        IEnumerator<Position> iterator,
        GraphExecutionScope scope
    )
    {
        var previous = _positions.Scope;
        _positions.Scope = scope;

        try
        {
            return iterator.MoveNext();
        }
        finally
        {
            _positions.Scope = previous;
        }
    }

    /// <summary>Opens the owned tree iterator with initialization charged to the selected execution scope.</summary>
    /// <returns>The iterator disposed by the calling read method through its using declaration.</returns>
    private IEnumerator<Position> OpenIterator(
        SortedSet<Position> view,
        bool reverse,
        GraphExecutionScope scope
    )
    {
        var previous = _positions.Scope;
        _positions.Scope = scope;

        try
        {
            // WHY: SortedSet initializes its traversal stack here; the calling read owns disposal through using.
            // ReSharper disable once NotDisposedResourceIsReturned
            return (reverse
                ? view.Reverse()
                : view).GetEnumerator();
        }
        finally
        {
            _positions.Scope = previous;
        }
    }

    private static IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadEmpty(
        GraphQueryOptions? options,
        GraphExecutionScope? sharedScope,
        CancellationToken cancellationToken
    )
    {
        var scope = sharedScope
            ?? new GraphExecutionScope(
                options ?? throw new InvalidOperationException("An ordered read requires execution limits or a scope."),
                cancellationToken);

        scope.Checkpoint(cancellationToken);

        yield break;
    }
}
