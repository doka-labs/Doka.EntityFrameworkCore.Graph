namespace Doka.Graph;

/// <summary>Opens availability independently for each demanded range under the same qualified source/view.</summary>
internal interface IGraphJourneyAvailabilitySource
{
    /// <summary>Gets a proved whole-source unbounded shape, never an inference from a loaded batch.</summary>
    bool IsUnbounded { get; }

    /// <summary>Opens after the consumer reserves cursor administration; requests need not be chronological.</summary>
    ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
