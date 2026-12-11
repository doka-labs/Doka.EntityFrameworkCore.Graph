namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Reads a finite native relation in bounded pages under the existing execution owner.</summary>
internal interface IGraphFeatureCursor<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    ValueTask<IGraphFeaturePage<TNodeKey>?> ReadAsync(
        int maximum,
        CancellationToken cancellationToken
    );
}
