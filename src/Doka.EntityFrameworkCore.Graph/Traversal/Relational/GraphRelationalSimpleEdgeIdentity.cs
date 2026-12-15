namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Caches a typed call to the existing core simple-key constructor, without alternate identity rules.
/// </summary>
internal static class GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private static readonly Lazy<Func<TNodeKey, TNodeKey, EdgeKind, TEdgeKey>> s_factory = new(
        BuildFactory,
        LazyThreadSafetyMode.ExecutionAndPublication);

    [UsedImplicitly]
    internal static Func<TNodeKey, TNodeKey, EdgeKind, TEdgeKey> Constructor => s_factory.Value;

    private static Func<TNodeKey, TNodeKey, EdgeKind, TEdgeKey> BuildFactory()
    {
        if (typeof(TEdgeKey) != typeof(SimpleEdgeKey<TNodeKey>))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "A simple graph requires its typed core simple-edge identity.");
        }

        var source = Expression.Parameter(typeof(TNodeKey), "source");
        var target = Expression.Parameter(typeof(TNodeKey), "target");
        var kind = Expression.Parameter(typeof(EdgeKind), "kind");
        var constructor =
            typeof(SimpleEdgeKey<TNodeKey>).GetConstructor([typeof(TNodeKey), typeof(TNodeKey), typeof(EdgeKind)])!;

        // WHY: This closed typed delegate avoids boxing a struct key or reflecting for
        // each edge. Its body still calls the sole core constructor and its validation.
        return Expression
            .Lambda<Func<TNodeKey, TNodeKey, EdgeKind, TEdgeKey>>(
                Expression.New(constructor, source, target, kind),
                source,
                target,
                kind)
            .Compile();
    }
}
