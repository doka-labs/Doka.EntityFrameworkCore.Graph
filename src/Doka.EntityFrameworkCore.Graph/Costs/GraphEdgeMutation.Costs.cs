namespace Doka.EntityFrameworkCore.Graph;

[PublicAPI]
public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Selects the mapped exact nonnegative cost destination for this edge.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named cost role with its explicit sign contract.</param>
    /// <returns>A typed cost setter preserving this address and version preconditions.</returns>
    public GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        ValidateOperand();

        return new GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name, false);
    }

    /// <summary>Selects the mapped exact signed cost destination for this edge.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named cost role with its explicit sign contract.</param>
    /// <returns>A typed cost setter preserving this address and version preconditions.</returns>
    public GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphSignedCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        ValidateOperand();

        return new GraphEdgeCostMutation<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name, true);
    }
}
