namespace Doka.Graph;

public sealed partial class GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>
{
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

    /// <summary>Starts strictly beyond a complete immutable entry in the selected traversal order.</summary>
    internal IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Seek(
        GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> anchor,
        bool reverse,
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        var boundary = new Position(anchor, 0);
        var entries = ReadRange(
            reverse
                ? new Position(default, -2)
                : boundary,
            reverse
                ? boundary
                : new Position(default, 2),
            reverse,
            null,
            scope,
            cancellationToken);

        // WHY: SortedSet includes the anchor itself. Skip only that complete identity, never all equal sort keys.
        using var reader = entries.GetEnumerator();

        if (reader.MoveNext()
            && !_referenceEquality.Equals(reader.Current.Reference, anchor.Reference))
        {
            yield return reader.Current;
        }

        while (reader.MoveNext())
        {
            yield return reader.Current;
        }
    }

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
