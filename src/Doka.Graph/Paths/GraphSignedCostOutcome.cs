namespace Doka.Graph;

/// <summary>Distinguishes the three proved outcomes of explicitly signed path optimization.</summary>
[PublicAPI]
public enum GraphSignedCostOutcome
{
    /// <summary>A finite exact optimum and its minimum-hop witness were proved.</summary>
    Found,

    /// <summary>No admissible source-to-target route exists.</summary>
    NoRoute,

    /// <summary>A source-reachable target-relevant negative cycle prevents a finite cost minimum.</summary>
    NoFiniteMinimum,
}
