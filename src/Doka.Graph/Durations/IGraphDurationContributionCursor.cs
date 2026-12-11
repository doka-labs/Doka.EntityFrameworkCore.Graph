namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Produces complete demand-scoped raw functions or a classified failure, never fabricated EOF.</summary>
internal interface IGraphDurationContributionCursor : IAsyncDisposable
{
    GraphJourneyTemporalCoverage Coverage { get; }

    /// <summary>Returns bounded owned rows, or null only after demanded contributions are complete.</summary>
    /// <remarks>Demand completion alone does not certify exhaustion of an infinite recurrence.</remarks>
    ValueTask<GraphDurationContributionBatch?> ReadAsync(
        int maximumContributions,
        CancellationToken cancellationToken
    );
}
