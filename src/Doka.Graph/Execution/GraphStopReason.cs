namespace Doka.Graph;

/// <summary>Distinguishes completed exploration from exhaustion of an optional execution budget.</summary>
[PublicAPI]
public enum GraphStopReason
{
    /// <summary>The operation completed its required proof obligations.</summary>
    Completed,

    /// <summary>The elapsed execution budget was reached.</summary>
    ElapsedTimeLimit,

    /// <summary>The next required transition exceeds the cumulative examination limit.</summary>
    TransitionLimit,

    /// <summary>The next required record acquisition exceeds the retained-state limit.</summary>
    RetainedStateLimit,
}
