namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads a finite native relation in bounded pages under the existing execution owner.</summary>
internal interface IGraphFeatureCursor<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    ValueTask<IGraphFeaturePage<TNodeKey>?> ReadAsync(
        int maximum,
        CancellationToken cancellationToken
    );
}
