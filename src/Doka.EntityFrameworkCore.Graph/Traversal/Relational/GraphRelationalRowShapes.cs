namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Projects an existing node's stored canonical representative and admission fact.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalNodeRow<TNodeKey>(
    TNodeKey Key,
    bool Admitted,
    object?[] Locator
)
    where TNodeKey : notnull;

/// <summary>Projects endpoint facts without inventing a simple edge identity for missing native endpoints.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal record GraphRelationalEdgeRow<TNodeKey>(
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : IGraphFeatureEdgeFacts<TNodeKey>
    where TNodeKey : notnull;

/// <summary>Adds the actual mapped original identity only when the definition is a multigraph.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalEdgeRow<TNodeKey, TEdgeKey>(
    TNodeKey Source,
    TNodeKey Target,
    TEdgeKey Key,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : GraphRelationalEdgeRow<TNodeKey>(
    Source,
    Target,
    Kind,
    SourceExists,
    TargetExists,
    SourceAdmitted,
    TargetAdmitted,
    EdgeAdmitted,
    SourceClaims,
    TargetClaims)
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>
/// Caches a typed call to the existing core simple-key constructor, without alternate identity rules.
/// </summary>
internal static class GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private static readonly Lazy<Func<TNodeKey, TNodeKey, EdgeKind, TEdgeKey>> s_factory =
        new(BuildFactory, LazyThreadSafetyMode.ExecutionAndPublication);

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
        var constructor = typeof(SimpleEdgeKey<TNodeKey>)
            .GetConstructor([typeof(TNodeKey), typeof(TNodeKey), typeof(EdgeKind)])!;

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
