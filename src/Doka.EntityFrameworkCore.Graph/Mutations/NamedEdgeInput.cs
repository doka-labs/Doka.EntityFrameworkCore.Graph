namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies a named edge identity and its independent structure.</summary>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <param name="Key">The explicit edge identity.</param>
/// <param name="Structure">The claimed edge structure.</param>
[PublicAPI]
public sealed record NamedEdgeInput<TNodeKey, TEdgeKey>(
    TEdgeKey Key,
    EdgeInput<TNodeKey> Structure
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
