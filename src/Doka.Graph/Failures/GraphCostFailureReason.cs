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
