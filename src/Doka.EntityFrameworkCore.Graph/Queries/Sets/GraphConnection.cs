namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Combines a reached node and proof of a qualifying direct connection to its anchor.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <param name="Node">The reached node.</param>
/// <param name="IsDirect">Whether a qualifying direct edge exists in the requested direction.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly record struct GraphConnection<TGraphKey, TNodeKey>(
    NodeReference<TGraphKey, TNodeKey> Node,
    bool IsDirect
)
    where TGraphKey : notnull
    where TNodeKey : notnull;
