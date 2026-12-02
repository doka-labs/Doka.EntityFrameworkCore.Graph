namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies native before capture and withdrawal under the already admitted operation boundary.</summary>
internal interface IGraphHostAdjacencyPreparation
{
    /// <summary>Captures all applicable before witnesses without withdrawing a later capture's baseline.</summary>
    ValueTask CaptureBeforeAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Withdraws only captured dependents before the Host can change authoritative owners.</summary>
    ValueTask WithdrawBeforeAsync(
        CancellationToken cancellationToken
    );
}
