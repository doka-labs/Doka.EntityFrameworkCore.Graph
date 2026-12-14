namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>
{
    private HostRows? _hostRows;

    private bool CanKeepHostRows(
        ReadOnlySpan<(string Source, string Target)> pairs
    )
    {
        // WHY: Reuse one verified array only when the direct relation is still empty.
        // Limit both retained references and text, even for unusually wide Host keys.
        const int maximumPairs = 8 * MySqlGraphWriteProtection.HostBatch.EndpointLimit;
        if (_address is not null
            || _buffer.Count != 0
            || pairs.Length is <= InlineLimit or > maximumPairs
            || !CanBuffer())
        {
            return false;
        }

        var remaining = 32 * 1024;
        foreach (var (source, target) in pairs)
        {
            if (source.Length > remaining
                || target.Length > remaining - source.Length)
            {
                return false;
            }

            remaining -= source.Length + target.Length;
        }

        return true;
    }

    private void ReleaseHostRows()
    {
        if (_hostRows is { } rows)
        {
            Scope.Execution.Release(rows.Count);
            _hostRows = null;
        }
    }

    private async Task SpillHostRowsAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: A second operation or a composed query needs the native relation. Drain
        // the first operation in order, retaining its original operation index and kind.
        var rows = _hostRows ?? throw new InvalidOperationException("No verified Host rows are available.");
        foreach (var (source, target) in rows.Pairs)
        {
            Scope.Execution.Checkpoint(cancellationToken);
            Buffer([rows.Operation, rows.Change, EdgeKind.Directed, source, target]);
            if (_buffer.Count == BatchSize)
            {
                await FlushAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        ReleaseHostRows();
    }

    // WHY: The Host publication owner transfers its private, fully resolved pair array.
    // Construct typed references only for the batch being read. A full typed copy can
    // reach the large object heap even when the input fits in a small reference array.
    private sealed class HostRows : IReadOnlyList<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>
    {
        private readonly GraphReference<TGraphKey> _graph;

        internal HostRows(
            GraphReference<TGraphKey> graph,
            long operation,
            GraphDirectEdgeChangeKind change,
            (string Source, string Target)[] pairs
        )
        {
            _graph = graph;
            Operation = operation;
            Change = change;
            Pairs = pairs;
        }

        internal long Operation { get; }
        internal GraphDirectEdgeChangeKind Change { get; }
        internal (string Source, string Target)[] Pairs { get; }
        public int Count => Pairs.Length;

        public GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> this[
            int index
        ]
        {
            get
            {
                var source = (TNodeKey)(object)Pairs[index].Source;
                var target = (TNodeKey)(object)Pairs[index].Target;

                return DirectChange(_graph, Operation, Change, EdgeKind.Directed, source, target);
            }
        }

        public IEnumerator<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
