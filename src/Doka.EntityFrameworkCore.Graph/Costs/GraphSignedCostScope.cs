namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a mapped exact signed cost role in one immutable graph view.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
[PublicAPI]
public sealed class GraphSignedCostScope<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly string _name;
    private readonly GraphScope<TGraphKey, TNodeKey, TEdgeKey> _scope;

    internal GraphSignedCostScope(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        string name
    )
    {
        _scope = scope;
        _name = name;
    }

    /// <summary>Describes cost-then-hop optimization between two required population members.</summary>
    /// <param name="source">The complete required source key.</param>
    /// <param name="target">The complete required target key.</param>
    /// <returns>An immutable exact-cost query; construction performs no data IO.</returns>
    public GraphSignedCostQuery<TGraphKey, TNodeKey, TEdgeKey, TCost> PathsBetween(
        TNodeKey source,
        TNodeKey target
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        _scope.Binding.Validate();

        return new GraphSignedCostQuery<TGraphKey, TNodeKey, TEdgeKey, TCost>(_scope, _name, source, target);
    }
}
