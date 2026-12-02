namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects the exact or explicitly exploratory minimum-cost terminal.</summary>
[PublicAPI]
public enum CostQueryOperation
{
    /// <summary>Proves a complete minimum-cost outcome.</summary>
    Minimum,

    /// <summary>Permits a candidate and explicit incomplete proof after an eligible budget stop.</summary>
    ExploreMinimum,
}
