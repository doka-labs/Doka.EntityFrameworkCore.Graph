namespace Doka.Graph;

/// <summary>Identifies the requested temporal proof, independently of the algorithm used to obtain it.</summary>
[PublicAPI]
public enum GraphJourneyObjective
{
    /// <summary>Prove existence without requiring a reconstructed witness.</summary>
    Existence,

    /// <summary>Return one complete admissible timed witness without an optimization promise.</summary>
    Any,

    /// <summary>Minimize arrival, then original edge count.</summary>
    EarliestArrival,

    /// <summary>Minimize arrival minus first actual departure, then original edge count.</summary>
    Fastest,
}
