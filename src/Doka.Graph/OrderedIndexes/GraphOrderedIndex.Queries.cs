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
}
