namespace Doka.Graph;

/// <summary>Reports proved reachability, proved non-reachability, or an explicitly incomplete search.</summary>
[PublicAPI]
public sealed class GraphReachabilityExploration
{
    /// <summary>Creates an exploration answer after its search owners have finished cleanup.</summary>
    internal GraphReachabilityExploration(
        bool? isReachable,
        GraphStopReason stopReason
    )
    {
        IsReachable = isReachable;
        StopReason = stopReason;
    }

    /// <summary>Gets true or false only when proved; null means the incomplete search did not decide.</summary>
    public bool? IsReachable { get; }

    /// <summary>Gets whether the requested proof completed or which optional budget stopped it.</summary>
    public GraphStopReason StopReason { get; }

    /// <summary>Gets whether the operation completed its proof obligations.</summary>
    public bool IsComplete => StopReason is GraphStopReason.Completed;
}
