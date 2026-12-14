namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes effects within their handing callback; materialized copies own their results.</summary>
/// <typeparam name="T">The effect or projected result type.</typeparam>
[PublicAPI]
public sealed class GraphEffectSet<T>
{
    private readonly GraphEffectLifetime? _lifetime;
    private readonly Func<CancellationToken, Task>? _prepare;
    private readonly IQueryable<T> _query;

    private readonly GraphQueryRelation<T> _relation;

    // WHY: Only uncomposed reads can use proved rows. Where and Select must retain native
    // comparison, translation errors, and provider-specific projection behavior.
    private readonly IReadOnlyList<T>? _rows;
    private readonly Action<CancellationToken> _validate;

    internal GraphEffectSet(
        GraphQueryRelation<T> relation,
        Action<CancellationToken> validate,
        GraphEffectLifetime? lifetime = null,
        IReadOnlyList<T>? rows = null,
        Func<CancellationToken, Task>? prepare = null
    )
    {
        _prepare = prepare;
        _rows = rows;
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

        return new GraphEffectSet<T>(_relation.Where(predicate), _validate, _lifetime, prepare: _prepare);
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

        return new GraphEffectSet<TResult>(_relation.Select(selector), _validate, _lifetime, prepare: _prepare);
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
        if (_rows is not null)
        {
            return _rows.Count;
        }

        if (_prepare is not null)
        {
            await _prepare(cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }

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
        if (_rows is not null)
        {
            for (var offset = 0; offset < _rows.Count;)
            {
                var count = Math.Min(maximumRows, _rows.Count - offset);
                var copy = new T[count];

                for (var index = 0; index < count; index++)
                {
                    copy[index] = _rows[offset++];
                }

                Validate(cancellationToken);
                yield return copy;
                Validate(cancellationToken);
            }

            yield break;
        }

        if (_prepare is not null)
        {
            await _prepare(cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }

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
