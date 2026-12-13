namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphNodeIndexKdSearch<TGraphKey, TNodeKey>
{
    /// <summary>Keeps one bounded page of nearby generation ordinals for this traversal only.</summary>
    private sealed class Window : IDisposable
    {
        private const int Capacity = 64;
        private readonly GraphNodeIndexKdSearch<TGraphKey, TNodeKey> _owner;

        // WHY: EF reads detached property bags. Decode only a requested node, even when its siblings share a page.
        private readonly Dictionary<string, object>?[]? _rows;
        private long _start = -1;

        internal Window(
            GraphNodeIndexKdSearch<TGraphKey, TNodeKey> owner
        )
        {
            _owner = owner;

            // WHY: Speculative reads must never crowd out the real frontier under a Host retention ceiling.
            if (owner._execution.RemainingRetainedRecords is null
                && owner._generation.Count > 1)
            {
                var size = (int)Math.Min(Capacity, owner._generation.Count);
                owner._execution.Retain(size, GraphRetainedRole.Scratch);
                _rows = new Dictionary<string, object>?[size];
            }
        }

        public void Dispose()
        {
            if (_rows is not null)
            {
                _owner._execution.Release(_rows.Length, GraphRetainedRole.Scratch);
            }
        }

        internal async ValueTask<GraphNodeIndexStoredNode<TNodeKey>?> ReadAsync(
            long ordinal,
            CancellationToken cancellationToken
        )
        {
            ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
            var store = _owner._store;
            var generation = _owner._generation.Generation;

            if (_rows is null)
            {
                return await store
                    .ReadNodeAsync(generation, ordinal, cancellationToken)
                    .ConfigureAwait(false);
            }

            var start = ordinal - ordinal % _rows.Length;

            if (_start != start)
            {
                Array.Clear(_rows);
                var end = start + Math.Min(long.MaxValue - start, _rows.Length - 1);
                await store
                    .ReadWindowAsync(generation, start, end, _rows, cancellationToken)
                    .ConfigureAwait(false);

                _start = start;
            }

            store.Validate(cancellationToken);

            return _rows[(int)(ordinal - start)] is { } stored
                ? store.CaptureNode(stored)
                : null;
        }
    }
}
