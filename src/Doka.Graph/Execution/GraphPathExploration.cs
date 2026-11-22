namespace Doka.Graph;

/// <summary>Reports a proved structural path result or an explicitly undecided exploratory stop.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
public sealed class GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Creates an answer only after the complete witness, if any, has been reconstructed.</summary>
    internal GraphPathExploration(
        GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>? result,
        GraphStopReason stopReason
    )
    {
        Result = result;
        StopReason = stopReason;
    }

    /// <summary>Gets the proved result, or null when the incomplete search has not established one.</summary>
    /// <remarks>Null at a budget stop never means NoRoute.</remarks>
    public GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>? Result { get; }

    /// <summary>Gets whether the proof completed or which optional budget prevented it.</summary>
    public GraphStopReason StopReason { get; }

    /// <summary>Gets whether all requested path proof obligations completed.</summary>
    public bool IsComplete => StopReason is GraphStopReason.Completed;
}
