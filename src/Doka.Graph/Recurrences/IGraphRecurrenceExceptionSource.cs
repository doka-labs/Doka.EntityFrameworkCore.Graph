namespace Doka.Graph;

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
