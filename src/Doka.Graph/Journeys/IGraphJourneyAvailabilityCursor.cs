namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Produces true domains and truthful demand completion without exposing an open native reader.</summary>
internal interface IGraphJourneyAvailabilityCursor : IAsyncDisposable
{
    GraphJourneyTemporalCoverage Coverage { get; }

    /// <summary>Returns null only at complete demand EOF; that alone does not prove source-global exhaustion.</summary>
    ValueTask<GraphJourneyWindowBatch?> ReadAsync(
        int maximumWindows,
        CancellationToken cancellationToken
    );
}
