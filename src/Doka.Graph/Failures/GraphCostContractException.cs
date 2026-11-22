namespace Doka.Graph;

/// <summary>Identifies an invalid effective cost independently of its diagnostic message.</summary>
[PublicAPI]
public enum GraphCostFailureReason
{
    /// <summary>An eligible structural edge has no effective mapped cost.</summary>
    MissingValue,

    /// <summary>A negative value violates the explicitly selected nonnegative profile.</summary>
    NegativeValue,
}

/// <summary>Reports a cost mapping value that cannot participate in the selected path contract.</summary>
[PublicAPI]
public sealed class GraphCostContractException : GraphException
{
    /// <summary>Creates a classified cost failure without embedding graph keys or numeric payloads.</summary>
    internal GraphCostContractException(
        GraphCostFailureReason costReason
    ) : base(
        GraphErrorCode.InvalidData,
        costReason switch
        {
            GraphCostFailureReason.MissingValue => "An eligible graph edge has no effective cost.",
            GraphCostFailureReason.NegativeValue => "A negative cost violates the nonnegative graph profile.",
            _ => throw new ArgumentOutOfRangeException(nameof(costReason)),
        })
    {
        CostReason = costReason;
    }

    /// <summary>Gets the precise cost-value failure.</summary>
    public GraphCostFailureReason CostReason { get; }
}
