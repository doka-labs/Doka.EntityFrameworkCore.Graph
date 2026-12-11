namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
