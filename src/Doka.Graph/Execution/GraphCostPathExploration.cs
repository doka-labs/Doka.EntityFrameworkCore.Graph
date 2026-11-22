namespace Doka.Graph;

/// <summary>
/// Separates an admissible owned candidate from a complete proof after explicit exploratory execution.
/// </summary>
/// <typeparam name="TPath">The owned typed cost-path form returned by the selected native cost profile.</typeparam>
/// <typeparam name="TResult">The nonnegative or signed proved-result form consumed by the terminal.</typeparam>
[PublicAPI]
public sealed class GraphCostPathExploration<TPath, TResult>
    where TPath : class
    where TResult : class
{
    /// <summary>Creates an exploration from data already owned under the search's execution scope.</summary>
    internal GraphCostPathExploration(
        TPath? candidate,
        TResult? provenResult,
        GraphStopReason stopReason
    )
    {
        Candidate = candidate;
        ProvenResult = provenResult;
        StopReason = stopReason;
    }

    /// <summary>Gets a fully reconstructed admissible route, which alone does not prove optimality.</summary>
    public TPath? Candidate { get; }

    /// <summary>Gets a completed proof, or null when execution stopped without one.</summary>
    /// <remarks>Null on an incomplete search is unknown, not NoRoute or NoFiniteMinimum.</remarks>
    public TResult? ProvenResult { get; }

    /// <summary>Gets whether proof completed or which independent budget stopped it.</summary>
    public GraphStopReason StopReason { get; }

    /// <summary>Gets whether the requested proof completed.</summary>
    public bool IsComplete => StopReason is GraphStopReason.Completed;
}
