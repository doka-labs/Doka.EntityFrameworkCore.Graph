namespace Doka.EntityFrameworkCore.Graph;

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
    private readonly GraphEffectLifetime _lifetime;
    private readonly Func<CancellationToken, Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>>>? _readAll;

    internal GraphMutationEffects(
        GraphGroupReceipt receipt,
        GraphReachabilityDelta<TGraphKey, TNodeKey>? reachability,
        GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? directEdges,
        GraphEffectLifetime lifetime,
        Func<CancellationToken, Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>>>? readAll = null
    )
    {
        _lifetime = lifetime;
        _readAll = readAll;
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

    /// <summary>Materializes all requested sets together within the consume callback.</summary>
    /// <param name="cancellationToken">Cancels forward execution.</param>
    /// <returns>Owned results including the receipt and each requested set.</returns>
    /// <remarks>
    /// Providers may combine reads. This operation retains the complete output in memory.
    /// Use the individual effect sets for filtering, projection or bounded streaming.
    /// </remarks>
    /// <exception cref="GraphException">The consume callback has ended.</exception>
    public async Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>> ReadAllAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_readAll is not null)
        {
            var result = await _lifetime
                .TrackAsync(_readAll(cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);

            return result;
        }

        // WHY: Readers share the Host connection. Finish each result before opening the next one.
        var added = Reachability is null
            ? null
            : await Reachability
                .Added
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        var removed = Reachability is null
            ? null
            : await Reachability
                .Removed
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        var direct = DirectEdges is null
            ? null
            : await DirectEdges
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        Validate(cancellationToken);

        return new GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>(Receipt, added, removed, direct);
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        if (_lifetime.IsClosed)
        {
            throw new GraphException(GraphErrorCode.LifetimeExpired, "The mutation consume callback has ended.");
        }

        cancellationToken.ThrowIfCancellationRequested();
    }
}
