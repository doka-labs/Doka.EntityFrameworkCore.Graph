namespace Doka.EntityFrameworkCore.Graph;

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
