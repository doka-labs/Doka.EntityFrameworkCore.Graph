namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds instance and node keys for a simple graph using the shared structural edge key.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
[PublicAPI]
public abstract class GraphAccess<TGraphKey, TNodeKey>
    : GraphAccess<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull;
