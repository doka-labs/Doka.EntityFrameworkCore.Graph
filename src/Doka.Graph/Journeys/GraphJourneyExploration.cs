namespace Doka.Graph;

/// <summary>Separates completed proof from a complete valid incumbent held at an incomplete budget stop.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
public sealed class GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphJourneyExploration(
        GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>? result,
        GraphStopReason stopReason,
        GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? incumbent = null
    )
    {
        if (stopReason is not (GraphStopReason.Completed
            or GraphStopReason.ElapsedTimeLimit
            or GraphStopReason.TransitionLimit
            or GraphStopReason.RetainedStateLimit))
        {
            throw new ArgumentOutOfRangeException(nameof(stopReason));
        }

        if (stopReason is GraphStopReason.Completed != result is not null
            || (result is not null && incumbent is not null && !ReferenceEquals(result.Journey, incumbent)))
        {
            throw new ArgumentException("A completed requested proof and an incomplete incumbent are distinct.");
        }

        Result = result;
        StopReason = stopReason;
        Incumbent = result?.Journey ?? incumbent;
    }

    /// <summary>Gets the completed requested proof, or null while that proof remains incomplete.</summary>
    public GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>? Result { get; }

    /// <summary>Gets only a complete valid witness; its presence at a budget stop does not prove an optimum.</summary>
    public GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? Incumbent { get; }

    /// <summary>Gets whether the search completed or which query budget stopped it.</summary>
    public GraphStopReason StopReason { get; }

    /// <summary>Gets whether the requested proof completed.</summary>
    public bool IsComplete => StopReason is GraphStopReason.Completed;
}
