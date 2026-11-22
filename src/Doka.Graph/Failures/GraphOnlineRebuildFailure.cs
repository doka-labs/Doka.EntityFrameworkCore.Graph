namespace Doka.Graph;

/// <summary>Identifies one explicitly Host-owned online rebuilding responsibility.</summary>
[PublicAPI]
public enum GraphRebuildPhaseKind
{
    /// <summary>Establishes durable capture while preserving the complete active guard.</summary>
    PrepareCapture,

    /// <summary>Copies a bounded batch of current missing owners into the captured target.</summary>
    Build,

    /// <summary>Validates and atomically publishes complete replacement coverage.</summary>
    Activate,

    /// <summary>Retires obsolete captured state after committed activation is proved.</summary>
    Cleanup,

    /// <summary>Recovers an interrupted capture without removing complete active protection.</summary>
    Abort,
}

/// <summary>Describes replacement activation independently of any earlier phase rollback.</summary>
[PublicAPI]
public enum GraphRebuildActivationState
{
    /// <summary>The replacement's committed activation could not be established.</summary>
    Unknown,

    /// <summary>A qualified observation established that the replacement is not active.</summary>
    NoReplacementActive,

    /// <summary>A qualified observation established that the replacement is active.</summary>
    ReplacementActive,
}

/// <summary>Describes the independently established need for remaining recovery work.</summary>
[PublicAPI]
public enum GraphRecoveryRequirement
{
    /// <summary>No reliable conclusion about remaining recovery was established.</summary>
    Unknown,

    /// <summary>The completed qualified boundary established that no recovery remains.</summary>
    NotRequired,

    /// <summary>The observed durable state still needs qualified recovery or cleanup.</summary>
    Required,
}

/// <summary>Preserves online failure facts after the complete invocation's failure handling.</summary>
/// <remarks>Local rollback does not undo earlier Host phase commits; unknown never means safe or false.</remarks>
[PublicAPI]
public sealed class GraphOnlineRebuildFailure
{
    internal GraphOnlineRebuildFailure(
        GraphRebuildPhaseKind? failedPhase,
        GraphRebuildActivationState activation,
        GraphRecoveryRequirement recovery
    )
    {
        FailedPhase = failedPhase;
        Activation = activation;
        Recovery = recovery;
    }

    /// <summary>Gets the failed phase, or null when no particular phase could be identified.</summary>
    public GraphRebuildPhaseKind? FailedPhase { get; }

    /// <summary>Gets the qualified committed replacement activation state.</summary>
    public GraphRebuildActivationState Activation { get; }

    /// <summary>Gets the independent need for remaining maintenance or recovery.</summary>
    public GraphRecoveryRequirement Recovery { get; }
}
