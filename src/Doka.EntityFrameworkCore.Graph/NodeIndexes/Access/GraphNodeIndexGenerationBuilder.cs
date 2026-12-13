namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>
/// Stages complete private generations before one atomic publication inside the existing write boundary.
/// </summary>
internal static class GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private static readonly ConditionalWeakTable<GraphNodeIndexDescriptor,
        IComparer<NodeReference<TGraphKey, TNodeKey>>> s_nodeOrders = new();

    internal static IComparer<NodeReference<TGraphKey, TNodeKey>> NodeOrder(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    ) => s_nodeOrders.GetValue(binding.Descriptor, _ => CreateNodeOrder(binding));

    private static Comparer<NodeReference<TGraphKey, TNodeKey>> CreateNodeOrder(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    )
    {
        var sourcePath = binding.Descriptor.Sources[0].SourcePath;
        var key = binding.Execution.Descriptor.Sources.Single(source => source.Path == sourcePath)
                .Key
            ?? throw new GraphMappingException("An index source has no complete node identity.");

        var order = GraphNodeIndexKeyOrder.CreateIdentity<TNodeKey>(key);

        // WHY: Every accepted reference belongs to the same bound graph; the complete canonical node key breaks ties.
        return Comparer<NodeReference<TGraphKey, TNodeKey>>.Create((left, right) => order.Compare(left.Key, right.Key));
    }

    internal static ValueTask<GraphKdIndexSnapshot<TGraphKey, TNodeKey>> BuildKdAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    ) => BuildKdAsync(binding, session, null, cancellationToken);

    internal static async ValueTask<GraphKdIndexSnapshot<TGraphKey, TNodeKey>> BuildKdAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session,
        GraphNodeIndexStoredGeneration? active,
        CancellationToken cancellationToken
    )
    {
        using var population = await GraphNodeIndexPopulation<TGraphKey, TNodeKey>
            .CaptureAsync(binding, session, cancellationToken)
            .ConfigureAwait(false);

        var order = NodeOrder(binding);
        var tree = population.BuildKd(binding, order, cancellationToken);
        var generation = Guid.NewGuid();

        if (binding.Descriptor.Storage is GraphNodeIndexStorage.Process)
        {
            var snapshot = new GraphKdIndexSnapshot<TGraphKey, TNodeKey>(binding, generation, tree, order);
            await CaptureProcessAsync(binding, session, snapshot, cancellationToken)
                .ConfigureAwait(false);

            return snapshot.Rebind(binding);
        }

        var store = new GraphNodeIndexGenerationStore<TNodeKey>(
            binding.Host,
            binding.Descriptor,
            binding.GraphInstance,
            session);

        var before = active
            ?? await store
                .ReadActiveAsync(cancellationToken)
                .ConfigureAwait(false);

        await store
            .WriteGenerationAsync(
                generation,
                tree.RootOrdinal,
                tree.Count,
                new GraphNodeIndexStreams<GraphNodeIndexStoredNode<TNodeKey>>(
                    KdRows(binding, population, tree, order, session.Execution)),
                cancellationToken)
            .ConfigureAwait(false);

        await PublishAsync(binding, store, before, generation, cancellationToken)
            .ConfigureAwait(false);

        return new GraphKdIndexSnapshot<TGraphKey, TNodeKey>(
            binding,
            new GraphNodeIndexStoredGeneration(generation, tree.RootOrdinal, tree.Count),
            order);
    }

    internal static ValueTask<GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>>
        BuildOrderedAsync<TSortKey>(
            GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
            GraphRelationalReadSession session,
            CancellationToken cancellationToken
        ) => BuildOrderedAsync<TSortKey>(binding, session, null, cancellationToken);

    internal static async ValueTask<GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>>
        BuildOrderedAsync<TSortKey>(
            GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
            GraphRelationalReadSession session,
            GraphNodeIndexStoredGeneration? active,
            CancellationToken cancellationToken
        )
    {
        using var population = await GraphNodeIndexPopulation<TGraphKey, TNodeKey>
            .CaptureAsync(binding, session, cancellationToken)
            .ConfigureAwait(false);

        var order = NodeOrder(binding);
        var generation = Guid.NewGuid();

        if (binding.Descriptor.Storage is GraphNodeIndexStorage.Process)
        {
            var index = binding.Descriptor;
            var encoding = binding.Host.Context.Database.ProviderName is "Microsoft.EntityFrameworkCore.Sqlite"
                ? await GraphNodeIndexKeyOrder
                    .ReadSqliteEncodingAsync(session, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            var sortOrder = GraphNodeIndexKeyOrder.Create<TSortKey>(
                index.Sources[0].SortKey
                ?? throw new GraphMappingException("An ordered index has no sort-key mapping."),
                index.Descending,
                index.NullOrder,
                binding.Execution.Descriptor.ProviderName
                ?? throw new GraphMappingException("The index has no qualified native provider."),
                encoding);

            var tree = population.BuildOrdered(binding, sortOrder, order, cancellationToken);
            var snapshot = new GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>(
                binding,
                generation,
                tree,
                order);

            await CaptureProcessAsync(binding, session, snapshot, cancellationToken)
                .ConfigureAwait(false);

            return snapshot.Rebind(binding);
        }

        var store = new GraphNodeIndexGenerationStore<TNodeKey>(
            binding.Host,
            binding.Descriptor,
            binding.GraphInstance,
            session);

        var before = active
            ?? await store
                .ReadActiveAsync(cancellationToken)
                .ConfigureAwait(false);

        long? root = population.Rows.Count is 0
            ? null
            : 0;

        await store
            .WriteGenerationAsync(
                generation,
                root,
                population.Rows.Count,
                new GraphNodeIndexStreams<GraphNodeIndexStoredNode<TNodeKey>>(
                    OrderedRows(binding, population, order, session.Execution)),
                cancellationToken)
            .ConfigureAwait(false);

        await PublishAsync(binding, store, before, generation, cancellationToken)
            .ConfigureAwait(false);

        return new GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>(
            binding,
            new GraphNodeIndexStoredGeneration(generation, root, population.Rows.Count),
            order);
    }

    private static async Task PublishAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexGenerationStore<TNodeKey> store,
        GraphNodeIndexStoredGeneration? before,
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        if (!await store
            .TryPublishAsync(before?.Generation, generation, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The protected index generation changed before publication.");
        }

        // WHY: A replacement is not an instruction to archive every prior population.
        // Keep only generations explicitly retained by local readers; other active work units own their native view.
        await store
            .PruneObsoleteAsync(
                candidate => GraphNodeIndexReaderPins<TGraphKey, TNodeKey>.HasReaders(binding, candidate),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task CaptureProcessAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session,
        IGraphNodeIndexProcessGeneration snapshot,
        CancellationToken cancellationToken
    )
    {
        var revision = binding.Descriptor.Visibility is GraphNodeIndexVisibility.Synchronous
            ? await new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session)
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false)
            : null;

        if (binding.Descriptor.Visibility is GraphNodeIndexVisibility.Synchronous
            && revision is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A synchronous process generation requires its initialized transactional revision owner.");
        }

        var slot = GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding);
        var previous = slot.Generation;
        var previousRevision = slot.Revision;

        // WHY: Child operations may read their own completed changes, but outer completion/cleanup can still fail.
        session.MutationBoundary?.RegisterProcessPublication(() =>
        {
            slot.Generation = previous;
            slot.Revision = previousRevision;
            snapshot.Invalidate();
        });

        slot.Generation = snapshot;
        slot.Revision = revision;
    }

    private static IEnumerable<GraphNodeIndexStoredNode<TNodeKey>> KdRows(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexPopulation<TGraphKey, TNodeKey> population,
        GraphKdIndex<TGraphKey, TNodeKey> tree,
        IComparer<NodeReference<TGraphKey, TNodeKey>> order,
        GraphExecutionScope execution
    )
    {
        using var ranked = new RankedRows(binding, population, order, execution);
        var nodes = tree.Inspect(execution);
        execution.Retain(checked((long)nodes.Count * 2), GraphRetainedRole.Scratch);

        try
        {
            var minimumRanks = new long[nodes.Count];

            if (tree.RootOrdinal is { } root)
            {
                MinimumRank(root);
            }

            // WHY: Tree ordinals describe topology; the independent identity rank controls deterministic box output.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var ordinal = 0; ordinal < nodes.Count; ordinal++)
            {
                execution.AcquireTransition();
                var node = nodes[ordinal];
                var captured = ranked.Find(node.Node.Key);

                yield return new GraphNodeIndexStoredNode<TNodeKey>(
                    node.Ordinal,
                    node.Node.Key,
                    captured.Row.SourceOrdinal,
                    node.Left,
                    node.Right,
                    node.Axis,
                    node.Coordinates.Span[node.Axis],
                    node.Coordinates.ToArray(),
                    [],
                    captured.Rank,
                    minimumRanks[ordinal]);
            }

            long MinimumRank(
                int ordinal
            )
            {
                execution.AcquireTransition();
                var node = nodes[ordinal];
                var minimum = ranked.Find(node.Node.Key)
                    .Rank;

                // WHY: This topology was just built by median partitioning, so recursion is logarithmically bounded.
                if (node.Left is { } left)
                {
                    minimum = Math.Min(minimum, MinimumRank(left));
                }

                if (node.Right is { } right)
                {
                    minimum = Math.Min(minimum, MinimumRank(right));
                }

                minimumRanks[ordinal] = minimum;

                return minimum;
            }
        }
        finally
        {
            execution.Release(checked((long)nodes.Count * 2), GraphRetainedRole.Scratch);
        }
    }

    private static IEnumerable<GraphNodeIndexStoredNode<TNodeKey>> OrderedRows(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexPopulation<TGraphKey, TNodeKey> population,
        IComparer<NodeReference<TGraphKey, TNodeKey>> order,
        GraphExecutionScope execution
    )
    {
        SortRows(binding, population, order, execution);

        // WHY: Persist node rank independently from O* values so native duplicate-key ordering stays deterministic.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var rank = 0; rank < population.Rows.Count; rank++)
        {
            execution.AcquireTransition();
            var row = population.Rows[rank];

            yield return new GraphNodeIndexStoredNode<TNodeKey>(
                rank,
                row.Key,
                row.SourceOrdinal,
                null,
                null,
                0,
                0,
                [],
                row.SortValues,
                rank);
        }
    }

    private static void SortRows(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexPopulation<TGraphKey, TNodeKey> population,
        IComparer<NodeReference<TGraphKey, TNodeKey>> order,
        GraphExecutionScope execution
    )
    {
        // WHY: The builder owns this closed population. No reader observes its original order, and no
        // structural change can invalidate the span. Only spatial topology needs a separate rank lookup.
        GraphKdSort.Sort(
            CollectionsMarshal.AsSpan(population.Rows),
            (left, right) => order.Compare(
                new NodeReference<TGraphKey, TNodeKey>(binding.Graph, left.Key),
                new NodeReference<TGraphKey, TNodeKey>(binding.Graph, right.Key)),
            execution);
    }

    private sealed class RankedRows : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Dictionary<TNodeKey, (GraphNodeIndexReadRow<TNodeKey> Row, long Rank)> _ranks;

        internal RankedRows(
            GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
            GraphNodeIndexPopulation<TGraphKey, TNodeKey> population,
            IComparer<NodeReference<TGraphKey, TNodeKey>> order,
            GraphExecutionScope execution
        )
        {
            _execution = execution;
            SortRows(binding, population, order, execution);
            execution.Retain(population.Rows.Count, GraphRetainedRole.Scratch);

            try
            {
                var rows = population.Rows;
                _ranks = new Dictionary<TNodeKey, (GraphNodeIndexReadRow<TNodeKey>, long)>(
                    rows.Count,
                    binding.NodeEquality(binding.Platform));

                // WHY: One lookup map reconnects compact tree nodes with their original source and assigned rank.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var rank = 0; rank < rows.Count; rank++)
                {
                    execution.AcquireTransition();
                    _ranks.Add(rows[rank].Key, (rows[rank], rank));
                }
            }
            catch
            {
                execution.Release(population.Rows.Count, GraphRetainedRole.Scratch);

                throw;
            }
        }

        public void Dispose() => _execution.Release(_ranks.Count, GraphRetainedRole.Scratch);

        internal (GraphNodeIndexReadRow<TNodeKey> Row, long Rank) Find(
            TNodeKey key
        ) => _ranks[key];
    }
}
