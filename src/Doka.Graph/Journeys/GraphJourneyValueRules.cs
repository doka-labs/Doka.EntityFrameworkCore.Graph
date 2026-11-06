namespace Doka.Graph;

/// <summary>Owns scalar journey value rules independently of structural and execution state.</summary>
internal static class GraphJourneyValueRules
{
    /// <summary>Preserves absence and zero while rejecting a negative explicitly supplied duration.</summary>
    /// <param name="value">The optional transfer, stay or waiting duration.</param>
    /// <param name="parameterName">The original consumer parameter used by its exception contract.</param>
    internal static void ValidateOptionalNonnegative(
        TimeSpan? value,
        string parameterName
    )
    {
        // WHY: Request limits, node facts and native validation must apply one scalar rule;
        // a missing optional value does not select a numeric default.
        if (value is { Ticks: < 0 })
        {
            throw new ArgumentOutOfRangeException(parameterName);
        }
    }

    /// <summary>Validates a selected availability rule without choosing an absent edge override.</summary>
    /// <param name="value">The explicitly selected rule.</param>
    /// <param name="parameterName">The original consumer parameter used by its exception contract.</param>
    internal static void ValidateAvailabilityRule(
        GraphEdgeAvailabilityRule value,
        string parameterName
    )
    {
        if (value is not (GraphEdgeAvailabilityRule.AtDeparture or GraphEdgeAvailabilityRule.Throughout))
        {
            throw new ArgumentOutOfRangeException(parameterName);
        }
    }
}
