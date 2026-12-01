namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Relaxes exact signed labels in a fair FIFO worklist with immutable negative-cycle witnesses.</summary>
internal static class GraphWorklistCostSearch
{
    /// <summary>Proves a finite fixed point or an actual source-reachable, target-relevant negative walk.</summary>
    internal static async ValueTask<int> RunAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        IGraphCostRelevance<TNodeKey> relevance,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        Action<int>? candidateChanged,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        if (!await relevance
            .ContainsAsync(start, cancellationToken)
            .ConfigureAwait(false))
        {
            return -1;
        }

        var work = new Worklist<TNodeKey>(execution, source.NodeComparer);
        Exception? failure = null;
        var result = -1;

        try
        {
            result = await RunCoreAsync(
                    source,
                    start,
                    target,
                    direction,
                    relevance,
                    execution,
                    state,
                    work,
                    candidateChanged,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var beforeCleanup = failure;
        failure = GraphReadCleanup.Capture(work, failure);
        state.NoteCleanupFailure(!ReferenceEquals(beforeCleanup, failure));
        GraphReadCleanup.Throw(failure);

        return result;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Keeps the worklist owner outside the failure boundary so cleanup cannot replace a read failure.
    /// </summary>
    private static async ValueTask<int> RunCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        IGraphCostRelevance<TNodeKey> relevance,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        Worklist<TNodeKey> work,
        Action<int>? candidateChanged,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var seed = state.Seed(start, false);
        work.Add(start);

        if (source.NodeComparer.Equals(start, target))
        {
            candidateChanged?.Invoke(seed);
        }

        while (work.TryTake(out var node))
        {
            execution.Checkpoint(cancellationToken);

            if (!state.TryCurrent(node, out var parent))
            {
                throw new InvalidOperationException("A queued weighted node has no current label.");
            }

            state.BeginWorklistExpansion(parent);
            var expansion = new GraphCostExpansion<TGraphKey, TNodeKey, TEdgeKey, TCost>(execution);
            var cycle = false;
            Exception? failure = null;

            try
            {
                await expansion
                    .OpenAsync(source, node, direction, cancellationToken)
                    .ConfigureAwait(false);

                while (await expansion
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false) is { } batch)
                {
                    for (var row = 0; row < batch.Count; row++)
                    {
                        // WHY: The relevance proof performs IO. Copy one scalar projection, never a span/ref
                        // over an await; its owning batch remains retained until expansion cleanup.
                        var projection = batch[row];

                        if (!GraphArcRules.Admit(
                                source.Rules,
                                source.NodeComparer,
                                node,
                                direction,
                                in projection.Structural,
                                execution)
                            || !await relevance
                                .ContainsAsync(projection.Structural.Neighbor, cancellationToken)
                                .ConfigureAwait(false))
                        {
                            continue;
                        }

                        if (ClosesCycle(
                            source,
                            target,
                            state,
                            work,
                            parent,
                            in projection,
                            candidateChanged))
                        {
                            cycle = true;

                            break;
                        }
                    }

                    if (cycle)
                    {
                        break;
                    }
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await expansion
                .CloseAsync(failure)
                .ConfigureAwait(false);

            state.NoteCleanupFailure(expansion.CleanupFailed);
            GraphReadCleanup.Throw(failure);
            state.EndExpansion();

            if (cycle)
            {
                return -2;
            }

            if (source is IGraphEdgePrefetchSource<TNodeKey> { IsPrefetchEnabled: true } prefetch)
            {
                await prefetch
                    .PrefetchEdgesAsync(work.Nodes, direction, execution, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        execution.Checkpoint(cancellationToken);

        return state.TryCurrent(target, out var winner)
            ? winner
            : -1;
    }

    /// <summary>Relaxes one admitted arc; true when it closes a negative cycle instead.</summary>
    private static bool ClosesCycle<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey target,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        Worklist<TNodeKey> work,
        int parent,
        in GraphCostArc<TNodeKey, TEdgeKey, TCost> projection,
        Action<int>? candidateChanged
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var cost = GraphCostRules.Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
            in projection,
            false);

        if (state.ClosesNegativeCycle(parent, projection.Structural.Neighbor, cost))
        {
            return true;
        }

        var improved = state.Improve(parent, in projection, cost, false, true);

        if (improved < 0)
        {
            return false;
        }

        work.Add(projection.Structural.Neighbor);

        if (source.NodeComparer.Equals(projection.Structural.Neighbor, target))
        {
            candidateChanged?.Invoke(improved);
        }

        return false;
    }

    /// <summary>Owns each queued node and its duplicate-suppression handle as two separate records.</summary>
    internal sealed class Worklist<TNodeKey> : IDisposable
        where TNodeKey : notnull
    {
        private readonly GraphExecutionScope _execution;
        private readonly Queue<TNodeKey> _queue = new();
        private readonly HashSet<TNodeKey> _queued;
        private bool _disposed;
        private long _retained;

        /// <summary>Binds queue and suppression ownership to the same qualified identity and execution.</summary>
        internal Worklist(
            GraphExecutionScope execution,
            IEqualityComparer<TNodeKey> comparer
        )
        {
            _execution = execution;
            _queued = new HashSet<TNodeKey>(comparer);
        }

        /// <summary>Borrows the actual future source anchors only for an explicitly enabled prefetch.</summary>
        internal IEnumerable<TNodeKey> Nodes => _queue;

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var retained = _retained;
            _retained = 0;
            _queue.Clear();
            _queued.Clear();

            if (_execution.Observations is { } observations)
            {
                observations.ChangeCapacity(GraphObservationStorage.SignedWorklist, _queue.EnsureCapacity(0), 0);
                observations.ChangeCapacity(GraphObservationStorage.SignedWorklistIndex, _queued.EnsureCapacity(0), 0);
            }

            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, retained, null));
        }

        /// <summary>Queues a changed anchor once; a publication failure requires final owner disposal.</summary>
        internal void Add(
            TNodeKey node
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_queued.Contains(node))
            {
                return;
            }

            _execution.Retain(2);

            // WHY: A comparer or allocation can fail between index and queue publication. The owner
            // retains this reservation until take/disposal; compensation must never re-enter Host hashing.
            _retained += 2;
            var observations = _execution.Observations;
            var oldCapacity = observations is null
                ? 0
                : _queue.EnsureCapacity(0);

            var oldIndexCapacity = observations is null
                ? 0
                : _queued.EnsureCapacity(0);

            try
            {
                if (!_queued.Add(node))
                {
                    throw new InvalidOperationException("The signed worklist identity changed during publication.");
                }

                _queue.Enqueue(node);
            }
            finally
            {
                observations?.ChangeCapacity(
                    GraphObservationStorage.SignedWorklist,
                    oldCapacity,
                    _queue.EnsureCapacity(0));

                observations?.ChangeCapacity(
                    GraphObservationStorage.SignedWorklistIndex,
                    oldIndexCapacity,
                    _queued.EnsureCapacity(0));
            }
        }

        /// <summary>Transfers the next anchor only after successful removal of its suppression entry.</summary>
        internal bool TryTake(
            out TNodeKey node
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_queue.TryPeek(out var found))
            {
                node = default!;

                return false;
            }

            // WHY: Native key comparison can throw. Remove the index while the queue and its owned
            // reservation are still intact; the following dequeue invokes no user code.
            if (!_queued.Remove(found))
            {
                throw new InvalidOperationException("A queued signed node lost its duplicate-suppression entry.");
            }

            _queue.Dequeue();
            _retained -= 2;
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 2, null));
            node = found;

            return true;
        }
    }
}
