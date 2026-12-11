namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Owns native marker and session work; the shared runner owns ordering and failure publication.</summary>
internal interface IGraphRelationalMutationScope<TWitness> : IAsyncDisposable
    where TWitness : class, IGraphRelationalMutationWitness
{
    /// <summary>Completes native work and closes the owned reference while retaining cleanup gates.</summary>
    ValueTask CompleteAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Attempts native marker rollback, release and close using the cleanup token.</summary>
    ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Samples the original native transaction without reopening or borrowing forward budget.</summary>
    ValueTask<TWitness?> CaptureWitnessAsync(
        CancellationToken cleanupCancellationToken
    );
}
