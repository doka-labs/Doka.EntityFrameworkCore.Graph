namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates exact initial-to-final gained and lost pairs.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphReachabilityDelta<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphReachabilityDelta(
        GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> added,
        GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> removed
    )
    {
        Added = added;
        Removed = removed;
    }

    /// <summary>Gets pairs absent initially and present finally.</summary>
    public GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> Added { get; }

    /// <summary>Gets pairs present initially and absent finally.</summary>
    public GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>> Removed { get; }
}
