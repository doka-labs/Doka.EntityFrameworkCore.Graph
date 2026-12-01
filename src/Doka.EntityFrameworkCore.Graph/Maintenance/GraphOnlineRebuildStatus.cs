namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports current online recovery needs without exporting a resumable job or changing state.</summary>
[PublicAPI]
public sealed class GraphOnlineRebuildStatus
{
    internal GraphOnlineRebuildStatus(
        GraphRebuildActivationState activation,
        GraphRecoveryRequirement recovery,
        GraphRebuildPhaseKind? requiredPhase
    )
    {
        Activation = activation;
        Recovery = recovery;
        RequiredPhase = requiredPhase;
    }

    /// <summary>Gets the qualified committed replacement activation state.</summary>
    public GraphRebuildActivationState Activation { get; }

    /// <summary>Gets the independently observed need for remaining recovery.</summary>
    public GraphRecoveryRequirement Recovery { get; }

    /// <summary>Gets the explicit recovery phase, or null when no safe phase was established.</summary>
    public GraphRebuildPhaseKind? RequiredPhase { get; }
}
