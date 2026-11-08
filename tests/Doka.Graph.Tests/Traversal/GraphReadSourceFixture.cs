namespace Doka.Graph.Tests;

/// <summary>Provides controlled bounded reads; it proves core contracts, not database/provider qualification.</summary>
internal sealed class GraphReadSourceFixture<TNodeKey> : IGraphReadSource<string, TNodeKey, int>
    where TNodeKey : notnull
{
    private readonly IReadOnlyList<TestEdge<TNodeKey>> _edges;
    private readonly Dictionary<TNodeKey, GraphNodeInspection<TNodeKey>> _nodes;

    internal GraphReadSourceFixture(
        IReadOnlyList<TNodeKey> nodes,
        IReadOnlyList<TestEdge<TNodeKey>> edges,
        GraphRules? rules = null,
        IEqualityComparer<TNodeKey>? comparer = null,
        IEqualityComparer<int>? edgeComparer = null
    )
    {
        NodeComparer = comparer ?? EqualityComparer<TNodeKey>.Default;
        EdgeComparer = edgeComparer ?? EqualityComparer<int>.Default;
        Rules = rules ?? new GraphRules(GraphKind.Directed, true, true);
        _nodes = new Dictionary<TNodeKey, GraphNodeInspection<TNodeKey>>(NodeComparer);
        _edges = edges;

        // WHY: Read the indexed node input directly while constructing canonical fixture identities.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Count; index++)
        {
            _nodes.Add(nodes[index], new GraphNodeInspection<TNodeKey>(nodes[index]));
        }
    }

    internal int BatchSize { get; init; } = 2;

    internal bool ChargeInSource { get; init; }

    internal Exception? OpenFailure { get; init; }

    internal Exception? ReadFailure { get; init; }

    internal Exception? DisposeFailure { get; init; }

    internal Action? BeforeRead { get; init; }

    internal Action? OnDispose { get; init; }

    internal Func<CancellationToken, ValueTask>? OpenPause { get; init; }

    internal Func<CancellationToken, ValueTask>? ReadPause { get; init; }

    internal Func<ValueTask>? DisposePause { get; init; }

    internal int InspectCalls { get; private set; }

    internal int OpenCalls { get; private set; }

    internal int ReadCalls { get; private set; }

    internal int DisposeCalls { get; private set; }

    internal int ProjectedRows { get; private set; }

    internal int LargestBatch { get; private set; }

    internal int LiveCursors { get; private set; }

    internal bool ReaderOpen { get; private set; }

    internal GraphExecutionScope? LastExecution { get; private set; }

    public GraphReference<string> Graph { get; } = new("fixture");

    public GraphRules Rules { get; }

    public IEqualityComparer<TNodeKey> NodeComparer { get; }

    public IEqualityComparer<int> EdgeComparer { get; }

    public ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();
        execution.Checkpoint(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        InspectCalls++;
        LastExecution = execution;

        return ValueTask.FromResult(_nodes.GetValueOrDefault(key));
    }

    public async ValueTask<IGraphEdgeCursor<TNodeKey, int>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();
        execution.Checkpoint(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        OpenCalls++;

        if (OpenPause is { } pause)
        {
            await pause(cancellationToken);
            execution.Checkpoint(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (OpenFailure is { } failure)
        {
            throw failure;
        }

        LiveCursors++;

        return new Cursor(this, canonicalNode, direction, execution);
    }

    internal void Exclude(
        TNodeKey key
    ) => _nodes[key] = new GraphNodeInspection<TNodeKey>(_nodes[key].CanonicalKey, false);

    private void AssertClosedReader()
    {
        if (ReaderOpen)
        {
            throw new InvalidOperationException("A dependent operation observed an open native reader.");
        }
    }

    private sealed class Cursor : IGraphEdgeCursor<TNodeKey, int>
    {
        private readonly TNodeKey _current;
        private readonly GraphTraversalDirection _direction;
        private readonly GraphExecutionScope _execution;
        private readonly GraphReadSourceFixture<TNodeKey> _owner;
        private bool _disposed;
        private int _edgeIndex;

        internal Cursor(
            GraphReadSourceFixture<TNodeKey> owner,
            TNodeKey current,
            GraphTraversalDirection direction,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _current = current;
            _direction = direction;
            _execution = execution;
        }

        public async ValueTask<GraphEdgeBatch<TNodeKey, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.AssertClosedReader();
            _execution.Checkpoint(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _owner.ReadCalls++;
            _owner.BeforeRead?.Invoke();

            if (_owner.ReadPause is { } pause)
            {
                await pause(cancellationToken);
                _execution.Checkpoint(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (_owner.ReadFailure is { } failure)
            {
                throw failure;
            }

            GraphEdgeBatch<TNodeKey, int>? batch = null;
            _owner.ReaderOpen = true;

            try
            {
                while (_edgeIndex < _owner._edges.Count)
                {
                    var edge = _owner._edges[_edgeIndex++];
                    var source = _owner._nodes[edge.Source].CanonicalKey;
                    var target = _owner._nodes[edge.Target].CanonicalKey;
                    TNodeKey neighbor;
                    bool reversed;

                    if (edge.Kind is EdgeKind.Undirected)
                    {
                        if (_owner.NodeComparer.Equals(_current, source))
                        {
                            neighbor = target;
                            reversed = false;
                        }
                        else if (_owner.NodeComparer.Equals(_current, target))
                        {
                            neighbor = source;
                            reversed = true;
                        }
                        else
                        {
                            continue;
                        }
                    }
                    else if (_direction is GraphTraversalDirection.Forward
                        && _owner.NodeComparer.Equals(_current, source))
                    {
                        neighbor = target;
                        reversed = false;
                    }
                    else if (_direction is GraphTraversalDirection.Reverse
                        && _owner.NodeComparer.Equals(_current, target))
                    {
                        neighbor = source;
                        reversed = true;
                    }
                    else
                    {
                        continue;
                    }

                    batch ??= new GraphEdgeBatch<TNodeKey, int>(_execution, _owner.BatchSize);

                    if (_owner.ChargeInSource)
                    {
                        _execution.AcquireTransition();
                    }

                    batch.Append(
                        neighbor,
                        edge.Key,
                        edge.Kind,
                        reversed,
                        _owner._nodes[neighbor].IsAdmitted,
                        edge.IsAdmitted,
                        _owner.ChargeInSource);

                    _owner.ProjectedRows++;

                    if (batch.Count == _owner.BatchSize)
                    {
                        break;
                    }
                }

                _owner.LargestBatch = Math.Max(_owner.LargestBatch, batch?.Count ?? 0);

                return batch;
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
            finally
            {
                _owner.ReaderOpen = false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.AssertClosedReader();
            _owner.DisposeCalls++;
            _owner.OnDispose?.Invoke();

            try
            {
                if (_owner.DisposePause is { } pause)
                {
                    await pause();
                }
            }
            finally
            {
                _owner.LiveCursors--;
            }

            if (_owner.DisposeFailure is { } failure)
            {
                throw failure;
            }
        }
    }
}

/// <summary>Describes original test relation facts independently of the traversal implementation.</summary>
internal readonly record struct TestEdge<TNodeKey>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull;

/// <summary>Supplies deterministic monotonic ticks without sleeps or hardware timing assumptions.</summary>
internal sealed class TraversalTestClock : TimeProvider
{
    private long _timestamp;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _timestamp;

    internal void Advance(
        long ticks
    ) => _timestamp += ticks;
}
