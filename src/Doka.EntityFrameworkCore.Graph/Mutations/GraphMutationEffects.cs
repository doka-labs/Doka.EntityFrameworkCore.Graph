namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies a verified direct edge change.</summary>
[PublicAPI]
public enum GraphDirectEdgeChangeKind
{
    /// <summary>A logical edge was added.</summary>
    Added,

    /// <summary>A logical edge was removed.</summary>
    Removed,

    /// <summary>Mapped edge data changed.</summary>
    DataChanged,

    /// <summary>Mapped edge availability changed.</summary>
    AvailabilityChanged,

    /// <summary>Mapped edge duration changed.</summary>
    DurationChanged,

    /// <summary>Mapped edge cost changed.</summary>
    CostChanged,
}

/// <summary>Attributes a direct logical edge effect to its operation.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <param name="OperationIndex">The zero-based child operation index.</param>
/// <param name="Kind">The verified change category.</param>
/// <param name="Edge">The complete canonical logical edge.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
    long OperationIndex,
    GraphDirectEdgeChangeKind Kind,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Identifies a pair whose exact reachability changed.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <param name="Source">The canonical source.</param>
/// <param name="Target">The canonical target.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record GraphReachabilityChange<TGraphKey, TNodeKey>(
    NodeReference<TGraphKey, TNodeKey> Source,
    NodeReference<TGraphKey, TNodeKey> Target
)
    where TGraphKey : notnull
    where TNodeKey : notnull;

/// <summary>Separates exact initial-to-final gained and lost pairs.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphReachabilityDelta<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphReachabilityDelta(
        GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> added,
        GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> removed
    )
    {
        Added = added;
        Removed = removed;
    }

    /// <summary>Gets pairs absent initially and present finally.</summary>
    public GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> Added { get; }

    /// <summary>Gets pairs present initially and absent finally.</summary>
    public GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> Removed { get; }
}

/// <summary>Hands explicitly requested effects to the group's consume callback.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
[PublicAPI]
public sealed class GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphMutationEffects(
        GraphGroupReceipt receipt,
        GraphReachabilityDelta<TGraphKey, TNodeKey>? reachability,
        GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? directEdges
    )
    {
        Receipt = receipt;
        Reachability = reachability;
        DirectEdges = directEdges;
    }

    /// <summary>Gets the operation receipt independently of optional effect sets.</summary>
    public GraphGroupReceipt Receipt { get; }

    /// <summary>Gets requested exact net reachability, or null when omitted.</summary>
    public GraphReachabilityDelta<TGraphKey, TNodeKey>? Reachability { get; }

    /// <summary>Gets requested direct edge changes, or null when omitted.</summary>
    public GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? DirectEdges { get; }
}

/// <summary>Composes effects within their handing callback; materialized copies own their results.</summary>
/// <typeparam name="T">The effect or projected result type.</typeparam>
[PublicAPI]
public sealed class GraphEffectSet<T>
{
    private readonly GraphEffectLifetime? _lifetime;
    private readonly IQueryable<T> _query;
    private readonly GraphQueryRelation<T> _relation;
    private readonly Action<CancellationToken> _validate;

    internal GraphEffectSet(
        GraphQueryRelation<T> relation,
        Action<CancellationToken> validate,
        GraphEffectLifetime? lifetime = null
    )
    {
        _relation = relation;
        _lifetime = lifetime;
        _query = relation.Query;
        _validate = validate;
    }

    /// <summary>Filters output without pruning traversal.</summary>
    /// <param name="predicate">The result predicate.</param>
    /// <returns>A description with the same handing lifetime.</returns>
    /// <exception cref="GraphException">
    /// The handing operation has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public GraphEffectSet<T> Where(
        Expression<Func<T, bool>> predicate
    )
    {
        Validate(CancellationToken.None);
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphEffectSet<T>(_relation.Where(predicate), _validate, _lifetime);
    }

    /// <summary>Projects effects without materializing the source relation.</summary>
    /// <typeparam name="TResult">The selected result type.</typeparam>
    /// <param name="selector">The qualified result projection.</param>
    /// <returns>A description with the same handing lifetime.</returns>
    /// <exception cref="GraphException">
    /// The handing operation has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public GraphEffectSet<TResult> Select<TResult>(
        Expression<Func<T, TResult>> selector
    )
    {
        Validate(CancellationToken.None);
        ArgumentNullException.ThrowIfNull(selector);

        return new GraphEffectSet<TResult>(_relation.Select(selector), _validate, _lifetime);
    }

    /// <summary>Returns an owned exact result list.</summary>
    /// <param name="cancellationToken">Cancels forward reading.</param>
    /// <returns>All selected results; budget failures do not return a partial exact list.</returns>
    /// <exception cref="GraphException">
    /// The handing operation has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public async Task<List<T>> ToListAsync(
        CancellationToken cancellationToken
    )
    {
        List<T> result = [];

        await foreach (var batch in ReadBatchesAsync(256, cancellationToken)

            // WHY: ReadBatchesAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            result.AddRange(batch);
        }

        return result;
    }

    /// <summary>Counts the complete selected result without materializing its rows.</summary>
    /// <param name="cancellationToken">Cancels forward execution.</param>
    /// <returns>The exact count.</returns>
    /// <exception cref="GraphException">
    /// The handing operation has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public async Task<long> LongCountAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var result = _lifetime is { } lifetime
            ? await lifetime
                .TrackAsync(_query.LongCountAsync(cancellationToken), cancellationToken)
                .ConfigureAwait(false)
            : await _query
                .LongCountAsync(cancellationToken)
                .ConfigureAwait(false);

        Validate(cancellationToken);

        return result;
    }

    /// <summary>Streams bounded row batches while retaining the handing lifetime.</summary>
    /// <param name="maximumRows">The positive row limit per batch.</param>
    /// <param name="cancellationToken">Cancels forward reading.</param>
    /// <returns>Owned batches; the reader itself must finish inside the consume callback.</returns>
    /// <exception cref="GraphException">
    /// The handing operation has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public async IAsyncEnumerable<IReadOnlyList<T>> ReadBatchesAsync(
        int maximumRows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);
        var batch = new List<T>(maximumRows);

        var native = _query
            .AsAsyncEnumerable()
            .GetAsyncEnumerator(cancellationToken);

        var reader = _lifetime?.Own(native) ?? native;
        await using var readerDisposal = reader.ConfigureAwait(false);

        while (true)
        {
            Validate(cancellationToken);

            if (!await reader
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                break;
            }

            Validate(cancellationToken);
            batch.Add(reader.Current);

            if (batch.Count == maximumRows)
            {
                yield return batch;
                batch = new List<T>(maximumRows);
            }
        }

        Validate(cancellationToken);

        if (batch.Count != 0)
        {
            yield return batch;
        }
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        if (_lifetime is { IsClosed: true })
        {
            throw Expired(null);
        }

        try
        {
            _validate(cancellationToken);
        }
        catch (ObjectDisposedException exception)
        {
            throw Expired(exception);
        }
    }

    private static GraphException Expired(
        Exception? innerException
    ) => new(
        GraphErrorCode.LifetimeExpired,
        "The effect set is used after the lifetime of its handing operation.",
        innerException);
}
