namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reuses shared exact-cost validation for declared constants and supplied typed values.</summary>
internal static class GraphCostConstant
{
    internal static void Validate<TCost>(
        TCost value,
        bool signed
    )
        where TCost : struct
    {
        // WHY: Each branch discards a different exact struct; a common object result would introduce boxing.
        // ReSharper disable once ConvertSwitchStatementToSwitchExpression
        switch (value)
        {
            case long integer:
                _ = GraphCostRules.Cost<long, ExactInteger, GraphLongCostArithmetic>(true, integer, !signed);
                break;
            case decimal fraction:
                _ = GraphCostRules.Cost<decimal, ExactDecimal, GraphDecimalCostArithmetic>(true, fraction, !signed);
                break;
            default:
                throw new InvalidOperationException("Only exact long and decimal cost roles are supported.");
        }
    }
}
