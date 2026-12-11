namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
