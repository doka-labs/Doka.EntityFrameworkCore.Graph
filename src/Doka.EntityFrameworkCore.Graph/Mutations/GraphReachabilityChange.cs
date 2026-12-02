namespace Doka.EntityFrameworkCore.Graph;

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
