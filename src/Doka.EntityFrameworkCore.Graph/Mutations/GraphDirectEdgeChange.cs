namespace Doka.EntityFrameworkCore.Graph;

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
