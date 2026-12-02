namespace Doka.EntityFrameworkCore.Graph;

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
