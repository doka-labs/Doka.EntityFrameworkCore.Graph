namespace Doka.Graph;

/// <summary>Distinguishes a completed positive journey proof from completed proof of no admissible journey.</summary>
[PublicAPI]
public enum GraphJourneyOutcome
{
    /// <summary>The requested positive proof completed.</summary>
    Found,

    /// <summary>Complete relevant exhaustion proved absence.</summary>
    NoRoute,
}

/// <summary>Owns a completed requested proof without labeling an arbitrary witness as an optimum.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
public sealed class GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphJourneyResult(
        GraphJourneyObjective objective,
        bool exists,
        GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? journey = null
    )
    {
        GraphJourneyRequest.ValidateObjective(objective);

        if ((!exists && journey is not null)
            || (exists && objective is not GraphJourneyObjective.Existence && journey is null))
        {
            throw new ArgumentException("The completed proof does not match its requested witness.", nameof(journey));
        }

        Objective = objective;
        Outcome = exists
            ? GraphJourneyOutcome.Found
            : GraphJourneyOutcome.NoRoute;

        Journey = journey;
    }

    /// <summary>Gets the requested proof that actually completed.</summary>
    public GraphJourneyObjective Objective { get; }

    /// <summary>Gets completed positive proof or completed negative proof.</summary>
    public GraphJourneyOutcome Outcome { get; }

    /// <summary>Gets whether a complete admissible journey exists.</summary>
    public bool Exists => Outcome is GraphJourneyOutcome.Found;

    /// <summary>Gets the owned witness; existence-only proofs need not reconstruct one.</summary>
    public GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? Journey { get; }

    /// <summary>Gets whether a positive result proved the requested time and hop optimum.</summary>
    public bool IsOptimal => Exists
        && Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest;
}
