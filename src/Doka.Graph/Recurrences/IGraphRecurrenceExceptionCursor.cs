namespace Doka.Graph;

/// <summary>Supplies sorted disjoint positive exception ranges in bounded owned batches.</summary>
/// <remarks>Any native reader must be closed before handing a batch to dependent recurrence work.</remarks>
internal interface IGraphRecurrenceExceptionCursor : IAsyncDisposable
{
    /// <summary>Returns a bounded owned batch or null EOF without allocating an EOF-only batch.</summary>
    ValueTask<GraphWindowBatch?> ReadAsync(
        CancellationToken cancellationToken
    );
}
