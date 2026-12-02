namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphNodeIndexQuery<TResult>
{
    /// <summary>Resolves current detached Host entities while retaining every captured index result.</summary>
    /// <typeparam name="TEntity">The explicitly requested mapped Host entity type.</typeparam>
    /// <returns>A deferred query distinguishing missing current nodes from present entities.</returns>
    /// <remarks>Resolution respects graph scope and Host query filters and never attaches entities.</remarks>
    public GraphNodeIndexQuery<GraphNodeIndexResolution<TResult, TEntity>> ResolveCurrent<TEntity>()
        where TEntity : class => ResolveCurrent<TEntity, TEntity>(static entity => entity);

    /// <summary>Resolves current Host data separately from the captured index values.</summary>
    /// <typeparam name="TEntity">The explicitly selected mapped Host entity type.</typeparam>
    /// <typeparam name="TProjection">The requested projection result type.</typeparam>
    /// <param name="projection">The ordinary EF projection over current visible Host data.</param>
    /// <returns>A bounded, deferred query preserving omission separately from a successful null projection.</returns>
    public GraphNodeIndexQuery<GraphNodeIndexResolution<TResult, TProjection>> ResolveCurrent<TEntity, TProjection>(
        Expression<Func<TEntity, TProjection>> projection
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(projection);
        _validate();
        var binding = _projection
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Current Host resolution requires the query's bound node-index source.");

        var projector = new GraphNodeIndexProjector<TResult, TEntity, TProjection>(binding, projection);
        var nextBinding = new GraphNodeIndexProjectionBinding<GraphNodeIndexResolution<TResult, TProjection>>(
            binding.Host,
            binding.GraphKey,
            binding.Index,
            binding.Platform,
            (value, key) => binding.SplitNodeKey(value.IndexValue, key),
            projector.ReadInSessionAsync);

        return new GraphNodeIndexQuery<GraphNodeIndexResolution<TResult, TProjection>>(
            GraphQueryFingerprint.Create(_positionBinding, [projection], []),
            _options,
            _validate,
            projector.ReadAsync,
            nextBinding);
    }
}
