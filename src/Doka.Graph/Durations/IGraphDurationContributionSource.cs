namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Opens exact contributions per demand under the original view, clock and Count authority.</summary>
internal interface IGraphDurationContributionSource
{
    /// <summary>Reopens for arbitrary demand order after the consumer reserves cursor administration.</summary>
    ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
