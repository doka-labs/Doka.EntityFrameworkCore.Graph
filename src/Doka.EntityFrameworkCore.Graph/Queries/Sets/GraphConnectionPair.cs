namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains the origin and destination of one reachable pair.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <param name="Source">The source of the reachable pair.</param>
/// <param name="Target">The target of the reachable pair.</param>
/// <param name="IsDirect">Whether a qualifying direct edge also connects this pair.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly record struct GraphConnectionPair<TGraphKey, TNodeKey>(
    NodeReference<TGraphKey, TNodeKey> Source,
    NodeReference<TGraphKey, TNodeKey> Target,
    bool IsDirect
)
    where TGraphKey : notnull
    where TNodeKey : notnull;
