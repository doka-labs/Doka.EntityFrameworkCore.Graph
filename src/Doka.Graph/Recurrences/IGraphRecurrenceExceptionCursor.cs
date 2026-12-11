namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Recurrence owners accept any exception source and await its release; ProbeRecurrenceExceptions covers a source
// whose release suspends. The built-in window-set cursor releases synchronously and also implements IDisposable.
/// <summary>Supplies sorted disjoint positive exception ranges in bounded owned batches.</summary>
/// <remarks>Any native reader must be closed before handing a batch to dependent recurrence work.</remarks>
internal interface IGraphRecurrenceExceptionCursor : IAsyncDisposable
{
    /// <summary>Returns a bounded owned batch or null EOF without allocating an EOF-only batch.</summary>
    ValueTask<GraphWindowBatch?> ReadAsync(
        CancellationToken cancellationToken
    );
}
