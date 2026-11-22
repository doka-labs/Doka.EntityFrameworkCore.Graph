namespace Doka.Graph;

/// <summary>Selects when an edge must remain available during a temporal traversal.</summary>
[PublicAPI]
public enum GraphEdgeAvailabilityRule
{
    /// <summary>Require edge availability at the departure instant.</summary>
    AtDeparture,

    /// <summary>
    /// Require edge availability throughout the traversal under the shared half-open interval contract.
    /// </summary>
    Throughout,
}
