namespace Doka.Graph;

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
