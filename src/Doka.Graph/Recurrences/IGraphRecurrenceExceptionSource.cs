namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Reads one rule's complete requested exceptions under the operation's bound read view.</summary>
/// <remarks>The immutable rule descriptor does not retain this host-bound execution source.</remarks>
internal interface IGraphRecurrenceExceptionSource
{
    /// <summary>Opens after the consumer reserves cursor administration; no host context ownership transfers.</summary>
    ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
