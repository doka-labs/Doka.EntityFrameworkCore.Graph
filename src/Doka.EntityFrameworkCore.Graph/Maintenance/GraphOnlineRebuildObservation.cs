namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports the complete current durable ownership tuple in one native observation.</summary>
internal readonly record struct GraphOnlineRebuildObservation(
    bool MatchesOperation,
    ulong Generation,
    ulong PreviousGeneration,
    GraphOnlineRebuildStage Stage,
    ulong? ActiveGeneration,
    ulong? TargetGeneration,
    byte[]? Token = null,
    ulong Revision = 0
)
{
    /// <summary>Checks the complete stage/publication relation before classifying safe recovery facts.</summary>
    internal bool IsCoherent => Generation == 0
        ? PreviousGeneration == 0
        && Revision == 0
        && Token is null
        && TargetGeneration is null
        && Stage is GraphOnlineRebuildStage.Cleaned or GraphOnlineRebuildStage.Aborted
        : PreviousGeneration > 0
        && Generation != PreviousGeneration
        && Revision > 0
        && Token is { Length: 32 }
        && Stage switch
        {
            GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built =>
                ActiveGeneration == PreviousGeneration && TargetGeneration == Generation,
            GraphOnlineRebuildStage.Activated
                or GraphOnlineRebuildStage.Cleaning
                or GraphOnlineRebuildStage.Cleaned =>
                ActiveGeneration == Generation && TargetGeneration is null,
            GraphOnlineRebuildStage.Aborted =>
                ActiveGeneration == PreviousGeneration && TargetGeneration is null,
            _ => false,
        };

    internal GraphRebuildActivationState Activation => true switch
    {
        _ when !MatchesOperation || !IsCoherent => GraphRebuildActivationState.Unknown,
        _ when Generation == 0 => GraphRebuildActivationState.NoReplacementActive,
        _ when ActiveGeneration == Generation => GraphRebuildActivationState.ReplacementActive,
        _ when ActiveGeneration == PreviousGeneration => GraphRebuildActivationState.NoReplacementActive,
        _ => GraphRebuildActivationState.Unknown,
    };

    internal GraphRecoveryRequirement Recovery => true switch
    {
        _ when !MatchesOperation || !IsCoherent => GraphRecoveryRequirement.Unknown,
        _ when Stage is GraphOnlineRebuildStage.Cleaned or GraphOnlineRebuildStage.Aborted => GraphRecoveryRequirement
            .NotRequired,
        _ => GraphRecoveryRequirement.Required,
    };
}
