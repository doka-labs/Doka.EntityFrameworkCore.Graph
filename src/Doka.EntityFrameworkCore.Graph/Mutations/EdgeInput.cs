namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies original-edge structure without an entity, physical locator or implicit payload.</summary>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <param name="Source">The source key in this graph instance.</param>
/// <param name="Target">The target key in this graph instance.</param>
/// <param name="Kind">The explicit kind, or omission for a fixed directed or undirected definition.</param>
[PublicAPI]
public sealed record EdgeInput<TNodeKey>(
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind? Kind = null
)
    where TNodeKey : notnull;
