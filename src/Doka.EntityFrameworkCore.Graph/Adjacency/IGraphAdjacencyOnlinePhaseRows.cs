namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Supplies protected online effects without choosing durable phase order or stages.</summary>
internal interface IGraphAdjacencyOnlinePhaseRows
{
    ValueTask<bool> BuildAsync(
        CancellationToken cancellationToken
    );

    ValueTask ActivateAsync(
        CancellationToken cancellationToken
    );

    ValueTask WriteStageAsync(
        GraphOnlineRebuildStage stage,
        CancellationToken cancellationToken
    );

    ValueTask RetireTargetAsync(
        CancellationToken cancellationToken
    );

    ValueTask<bool> CleanupAsync(
        CancellationToken cancellationToken
    );

    ValueTask AdvanceRevisionAsync(
        ulong previous,
        CancellationToken cancellationToken
    );

    Exception Failure(
        string message
    );
}
