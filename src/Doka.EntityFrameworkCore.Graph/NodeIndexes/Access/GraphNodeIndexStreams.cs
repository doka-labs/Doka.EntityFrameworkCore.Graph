namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adapts an already bounded process iterator without adding tasks or scheduling per result.</summary>
internal sealed class GraphNodeIndexStreams<T> : IAsyncEnumerable<T>
{
    private readonly IEnumerable<T> _source;

    internal GraphNodeIndexStreams(
        IEnumerable<T> source
    )
    {
        _source = source;
    }

    /// <inheritdoc />
    public IAsyncEnumerator<T> GetAsyncEnumerator(
        CancellationToken cancellationToken
    ) => new Cursor(_source.GetEnumerator(), cancellationToken);

    private sealed class Cursor : IAsyncEnumerator<T>, IDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly IEnumerator<T> _source;

        internal Cursor(
            IEnumerator<T> source,
            CancellationToken cancellationToken
        )
        {
            _source = source;
            _cancellationToken = cancellationToken;
        }

        public T Current => _source.Current;

        public ValueTask<bool> MoveNextAsync()
        {
            _cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(_source.MoveNext());
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
            // WHY: Enumerator disposal releases retained search states even after cancellation or early termination.
            _source.Dispose();
        }
    }
}
