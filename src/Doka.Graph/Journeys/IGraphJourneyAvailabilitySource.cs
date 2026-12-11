namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
