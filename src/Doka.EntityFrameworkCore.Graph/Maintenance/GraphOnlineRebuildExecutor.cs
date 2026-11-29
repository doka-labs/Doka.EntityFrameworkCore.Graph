namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names durable online transitions independently of a disposable phase callback.</summary>
internal enum GraphOnlineRebuildStage : byte
{
    Capturing = 1,
    Built = 2,
    Activated = 3,
    Cleaned = 4,
    Aborted = 5,
    Cleaning = 6,
}

/// <summary>Owns invocation-local identity without serving as a durable public job handle.</summary>
internal sealed class GraphOnlineRebuildOperation
{
    // WHY: Ownership is opaque binary data, not a GUID codec. Thirty-two bytes share the already
    // qualified private digest transport and prevent a driver GUID interpretation of the token.
    internal GraphOnlineRebuildOperation(
        byte[]? token = null
    )
    {
        Token = token?.ToArray()
            ?? RandomNumberGenerator.GetBytes(32);
    }

    internal byte[] Token { get; }
    internal ulong Generation { get; set; }
    internal ulong PreviousGeneration { get; set; }
    internal GraphExecutionScope? Execution { get; init; }
    internal List<Exception>? PhaseFailures { get; set; }
    internal Exception? NativeFailure { get; set; }
    internal GraphFailureInfo? NativeFailureInfo { get; set; }
    internal DbTransaction? PhaseTransaction { get; set; }

    /// <summary>Refuses recovery against a still-owned or uninspectable actual Host transaction.</summary>
    internal bool HasUnfinishedPhaseTransaction
    {
        get
        {
            try
            {
                return PhaseTransaction?.Connection is not null;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }
}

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

/// <summary>Separates one current native phase from the shared Host callback/commit protocol.</summary>
internal interface IGraphOnlineRebuildExecutor
{
    IsolationLevel OnlineRebuildIsolation { get; }

    GraphSupport InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Reads committed ownership outside a phase transaction, without mutating or repairing state.</summary>
    Task<GraphOnlineRebuildObservation> ObserveOnlineRebuildAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation? operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull;

    /// <summary>Executes one bounded phase under the supplied original Host transaction.</summary>
    Task<GraphOnlineRebuildObservation> ExecuteOnlineRebuildPhaseAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
