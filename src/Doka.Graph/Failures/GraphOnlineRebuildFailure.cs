namespace Doka.Graph;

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
