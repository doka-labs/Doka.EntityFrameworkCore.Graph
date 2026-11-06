namespace Doka.Graph;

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
