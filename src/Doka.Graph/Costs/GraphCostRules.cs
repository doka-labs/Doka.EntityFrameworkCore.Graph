namespace Doka.Graph;

/// <summary>Owns explicit cost-value validation shared by the two weighted references.</summary>
internal static class GraphCostRules
{
    /// <summary>Preserves explicit missing/negative failures instead of erasing an edge or changing solver.</summary>
    internal static TExact Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        in GraphCostArc<TNodeKey, TEdgeKey, TCost> projection,
        bool requireNonnegative
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact> => Cost<TCost, TExact, TArithmetic>(
        projection.HasCost,
        projection.Cost,
        requireNonnegative);

    /// <summary>Validates one effective scalar without requiring a fabricated structural projection.</summary>
    internal static TExact Cost<TCost, TExact, TArithmetic>(

        // WHY: A missing effective scalar is rejected instead of costed.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        bool hasValue,
        TCost value,
        bool requireNonnegative
    )
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        if (!hasValue)
        {
            throw new GraphCostContractException(GraphCostFailureReason.MissingValue);
        }

        // WHY: Read projection, constant mapping and native value validation share the same
        // missing/sign rules without inventing neighbor or original-edge identities.
        var cost = TArithmetic.Import(value);

        return requireNonnegative && TArithmetic.Compare(cost, TArithmetic.Zero) < 0
            ? throw new GraphCostContractException(GraphCostFailureReason.NegativeValue)
            : cost;
    }
}
