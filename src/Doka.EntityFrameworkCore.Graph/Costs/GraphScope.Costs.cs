namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Selects one mapped exact nonnegative cost role.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named role and its explicit sign contract.</param>
    /// <returns>An immutable cost scope borrowing this scope's view and context rental.</returns>
    public GraphCostScope<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        Binding.Validate();

        return new GraphCostScope<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name);
    }

    /// <summary>Selects one mapped exact signed cost role.</summary>
    /// <typeparam name="TCost">The selected exact long or decimal type.</typeparam>
    /// <param name="costs">The named role and its explicit sign contract.</param>
    /// <returns>An immutable cost scope borrowing this scope's view and context rental.</returns>
    public GraphSignedCostScope<TGraphKey, TNodeKey, TEdgeKey, TCost> WithCosts<TCost>(
        GraphSignedCosts<TCost> costs
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(costs);
        Binding.Validate();

        return new GraphSignedCostScope<TGraphKey, TNodeKey, TEdgeKey, TCost>(this, costs.Name);
    }
}
