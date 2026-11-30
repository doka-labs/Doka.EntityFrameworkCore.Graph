namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            SqliteConnection connection,
            SnapshotContext context,
            IDbContextTransaction transaction,
            GraphReference<int> graph,
            GraphOrderedIndexSnapshot<int, long, long?> snapshot
        )
        {
            Connection = connection;
            Context = context;
            Transaction = transaction;
            Graph = graph;
            Snapshot = snapshot;
        }

        private SqliteConnection Connection { get; }
        internal SnapshotContext Context { get; }
        private IDbContextTransaction Transaction { get; }
        internal GraphReference<int> Graph { get; }
        internal GraphOrderedIndexSnapshot<int, long, long?> Snapshot { get; }

        public async ValueTask DisposeAsync()
        {
            // WHY: Cleanup attempts every resource independently and remains noncancelable after an assertion fails.
            var failure = GraphReadCleanup.Capture(Snapshot, null);
            failure = await GraphReadCleanup.CaptureAsync(Transaction, failure);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(Connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal GraphNodeIndexBinding<int, long> Binding()
        {
            var host = GraphBinding.Create(Context, typeof(SnapshotGraph));

            return new GraphNodeIndexBinding<int, long>(
                new GraphExecutionBinding<int>(host, Graph, null),
                "rank",
                GraphNodeIndexKind.Ordered,
                typeof(long?));
        }

        internal static async Task<Fixture> CreateAsync(
            bool process,
            bool descending,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True;Default Timeout=0");
            var options = new DbContextOptionsBuilder()
                .UseSqlite(
                    connection,
                    provider => provider
                        .CommandTimeout(0)
                        .UseGraphs())
                .Options;

            var context = descending
                ? new DescendingSnapshotContext(options)
                : new SnapshotContext(options);

            IDbContextTransaction? transaction = null;

            try
            {
                await connection.OpenAsync(cancellationToken);
                await context.Database.EnsureCreatedAsync(cancellationToken);
                context.Add(new Scope { Id = 1 });
                await context.SaveChangesAsync(cancellationToken);
                context.ChangeTracker.Clear();
                transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                var binding = GraphBinding.Create(context, typeof(SnapshotGraph));
                var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
                await using var session = await SqliteGraphReadPlatform.Instance
                    .OpenSessionAsync(binding, execution, cancellationToken);

                session.BindMutationBoundary(new TestBoundary());
                var graph = new GraphReference<int>(binding.ReferenceDomain, 1);
                var access = new GraphNodeIndexBinding<int, long>(
                    new GraphExecutionBinding<int>(binding, graph, null),
                    "rank",
                    GraphNodeIndexKind.Ordered,
                    typeof(long?));

                var index = access.Descriptor;
                var store = new GraphNodeIndexGenerationStore<long>(binding, index, GraphInstanceKey.Of(1), session);
                var generation = Guid.NewGuid();
                var nodeOrder = Comparer<NodeReference<int, long>>.Create(static (left, right) =>
                    left.Key.CompareTo(right.Key));

                GraphOrderedIndexSnapshot<int, long, long?> snapshot;

                if (process)
                {
                    var order = Comparer<long?>.Create((left, right) => (left, right) switch
                    {
                        (null, null) => 0,
                        (null, _) => descending
                            ? 1
                            : -1,
                        (_, null) => descending
                            ? -1
                            : 1,
                        _ => descending
                            ? right.Value.CompareTo(left.Value)
                            : left.Value.CompareTo(right.Value),
                    });

                    var tree = new GraphOrderedIndex<int, long, long?>(
                        graph,
                        order,
                        nodeOrder,
                        NodeReference.CreateComparer(EqualityComparer<int>.Default, EqualityComparer<long>.Default),
                        EqualityComparer<int>.Default);

                    tree.Set(new NodeReference<int, long>(graph, 1), null, cancellationToken);
                    tree.Set(new NodeReference<int, long>(graph, 2), 10, cancellationToken);
                    tree.Set(new NodeReference<int, long>(graph, 3), 10, cancellationToken);
                    tree.Set(new NodeReference<int, long>(graph, 4), 20, cancellationToken);
                    snapshot = new GraphOrderedIndexSnapshot<int, long, long?>(access, generation, tree, nodeOrder);
                }
                else
                {
                    await store.WriteGenerationAsync(
                        generation,
                        0,
                        4,
                        new GraphNodeIndexStreams<GraphNodeIndexStoredNode<long>>(
                            [Row(0, 1, null), Row(1, 2, 10), Row(2, 3, 10), Row(3, 4, 20)]),
                        cancellationToken);

                    await store.TryPublishAsync(null, generation, cancellationToken);
                    snapshot = new GraphOrderedIndexSnapshot<int, long, long?>(
                        access,
                        new GraphNodeIndexStoredGeneration(generation, 0, 4),
                        nodeOrder);
                }

                return new Fixture(connection, context, transaction, graph, snapshot);
            }
            catch (Exception failure)
            {
                // WHY: Failed setup never transfers ownership to Fixture, including cancellation during database IO.
                var cleanup = await GraphReadCleanup.CaptureAsync(transaction, failure);
                cleanup = await GraphReadCleanup.CaptureAsync(context, cleanup);
                cleanup = await GraphReadCleanup.CaptureAsync(connection, cleanup);
                GraphReadCleanup.Throw(cleanup);
                throw;
            }
        }

        private static GraphNodeIndexStoredNode<long> Row(
            long ordinal,
            long key,
            long? rank
        ) => new(
            ordinal,
            key,
            0,
            null,
            null,
            0,
            0,
            [],
            [rank]);

        internal ValueTask<GraphOrderedIndexSnapshot<int, long, CompositeKey>> CompositeAsync(
            bool process,
            CancellationToken cancellationToken
        ) => CreateViewAsync(
            "composite",
            process,
            [
                new CompositeKey(null, "z"), new CompositeKey(10, "b"), new CompositeKey(10, "a"),
                new CompositeKey(20, "a"), new CompositeKey(10, "a"),
            ],
            cancellationToken);

        internal ValueTask<GraphOrderedIndexSnapshot<int, long, long>> ConvertedAsync(
            bool process,
            CancellationToken cancellationToken
        ) => CreateViewAsync<long>("converted", process, [1, 2, 10], cancellationToken);

        internal ValueTask<GraphOrderedIndexSnapshot<int, long, long?>> EmptyAsync(
            bool process,
            CancellationToken cancellationToken
        ) => CreateViewAsync<long?>("rank", process, [], cancellationToken);

        private async ValueTask<GraphOrderedIndexSnapshot<int, long, TSortKey>> CreateViewAsync<TSortKey>(
            string name,
            bool process,
            IReadOnlyList<TSortKey> keys,
            CancellationToken cancellationToken
        )
        {
            var binding = GraphBinding.Create(Context, typeof(SnapshotGraph));
            var access = new GraphNodeIndexBinding<int, long>(
                new GraphExecutionBinding<int>(binding, Graph, null),
                name,
                GraphNodeIndexKind.Ordered,
                typeof(TSortKey));

            var generation = Guid.NewGuid();
            var nodeOrder = Comparer<NodeReference<int, long>>.Create(static (left, right) =>
                left.Key.CompareTo(right.Key));

            var descriptor = access.Descriptor;
            var sortKey = descriptor.Sources[0].SortKey
                ?? throw new InvalidOperationException("The test index has no sort-key mapping.");

            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            await using var session = await SqliteGraphReadPlatform.Instance
                .OpenSessionAsync(binding, execution, cancellationToken);

            if (process)
            {
                var encoding = await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, cancellationToken);
                var order = GraphNodeIndexKeyOrder.Create<TSortKey>(
                    sortKey,
                    descriptor.Descending,
                    descriptor.NullOrder,
                    binding.Descriptor.ProviderName
                    ?? throw new InvalidOperationException("The test graph has no native provider."),
                    encoding);

                var tree = new GraphOrderedIndex<int, long, TSortKey>(
                    Graph,
                    order,
                    nodeOrder,
                    NodeReference.CreateComparer(EqualityComparer<int>.Default, EqualityComparer<long>.Default),
                    EqualityComparer<int>.Default);

                // WHY: Test node identities intentionally follow the captured row ordinals for deterministic ties.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < keys.Count; index++)
                {
                    tree.Set(new NodeReference<int, long>(Graph, index + 1), keys[index], cancellationToken);
                }

                return new GraphOrderedIndexSnapshot<int, long, TSortKey>(access, generation, tree, nodeOrder);
            }

            session.BindMutationBoundary(new TestBoundary());
            var store = new GraphNodeIndexGenerationStore<long>(
                binding,
                access.Descriptor,
                GraphInstanceKey.Of(1),
                session);

            var rows = new GraphNodeIndexStoredNode<long>[keys.Count];

            // WHY: Native rows share the same deterministic identity ordinals as the process tree.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < keys.Count; index++)
            {
                var key = keys[index];
                var values = key is null
                    ? new object?[sortKey.Components.Count]
                    : GraphRelationalProjection.Split(sortKey, key);

                rows[index] = new GraphNodeIndexStoredNode<long>(
                    index,
                    index + 1,
                    0,
                    null,
                    null,
                    0,
                    0,
                    [],
                    values);
            }

            var previous = await store.ReadActiveAsync(cancellationToken);
            long? root = rows.Length is 0
                ? null
                : 0;

            await store.WriteGenerationAsync(
                generation,
                root,
                rows.Length,
                new GraphNodeIndexStreams<GraphNodeIndexStoredNode<long>>(rows),
                cancellationToken);

            await store.TryPublishAsync(previous?.Generation, generation, cancellationToken);

            return new GraphOrderedIndexSnapshot<int, long, TSortKey>(
                access,
                new GraphNodeIndexStoredGeneration(generation, root, rows.Length),
                nodeOrder);
        }

        internal async ValueTask DropAsync(
            CancellationToken cancellationToken
        )
        {
            var binding = GraphBinding.Create(Context, typeof(SnapshotGraph));
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            await using var session = await SqliteGraphReadPlatform.Instance
                .OpenSessionAsync(binding, execution, cancellationToken);

            session.BindMutationBoundary(new TestBoundary());
            var index = binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == "rank");
            var store = new GraphNodeIndexGenerationStore<long>(
                binding,
                index,
                GraphInstanceKey.Of(Graph.Key),
                session);

            await store.DropAsync(cancellationToken);
        }
    }

    private sealed class TestBoundary : GraphRelationalMutationBoundary
    {
        private int _effects;

        internal override bool HasQualifiedRollbackMarker => true;
        internal override bool MarkerCreationAttempted => true;
        internal override bool EffectsMayHaveDispatched => _effects != 0;

        // WHY: This storage fixture owns its SQLite transaction and records each real private command dispatch.
        internal override void BeforePrivateEffect() => _effects++;
    }

    /// <summary>Preserves complete graph and node key types in the test model.</summary>
    public sealed class SnapshotGraph : GraphAccess<int, long>;

    /// <summary>Declares a nullable typed ordered index with explicit null placement.</summary>
    public class SnapshotContext : DbContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public SnapshotContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the model-specific sort direction.</summary>
        protected virtual bool IsDescending => false;

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Scope>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Converted)
                .HasConversion(
                    value => "r" + value.ToString(CultureInfo.InvariantCulture),
                    value => ParseConverted(value));

            modelBuilder.HasGraph<SnapshotGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Scope>(scope => scope.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node =>
                {
                    node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    node.HasOrderedIndex<long?>(
                        "rank",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Rank)
                            .Descending(IsDescending)
                            .Nulls(
                                IsDescending
                                    ? GraphNodeIndexNullOrder.Last
                                    : GraphNodeIndexNullOrder.First)
                            .ToTables("SnapshotRank_", null));

                    var shape = GraphKey.Components(
                        (CompositeKey key) => new
                        {
                            key.Rank,
                            key.Label,
                        },
                        parts => new CompositeKey(parts.Rank, parts.Label));

                    node.HasOrderedIndex<CompositeKey>(
                        "composite",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(
                                shape,
                                row => new
                                {
                                    row.Rank,
                                    row.Label,
                                })
                            .Descending(IsDescending)
                            .Nulls(
                                IsDescending
                                    ? GraphNodeIndexNullOrder.Last
                                    : GraphNodeIndexNullOrder.First)
                            .ToTables("SnapshotComposite_", null));

                    node.HasOrderedIndex<long>(
                        "converted",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Converted)
                            .Descending(IsDescending)
                            .ToTables("SnapshotConverted_", null));
                });
            });
        }

        private static long ParseConverted(
            string value
        ) => long.Parse(value.AsSpan(1), CultureInfo.InvariantCulture);
    }

    /// <summary>Provides a distinct EF model-cache key for the descending test contract.</summary>
    public sealed class DescendingSnapshotContext : SnapshotContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public DescendingSnapshotContext(
            DbContextOptions options
        ) : base(options) { }

        /// <inheritdoc />
        protected override bool IsDescending => true;
    }

    /// <summary>Owns one explicit graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies a nullable ordered index input.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph-instance key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the complete node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the explicitly nullable sort value.</summary>
        public long? Rank { get; set; }

        /// <summary>Gets or sets the second composite sort coordinate.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Gets or sets an integer whose native text order differs from CLR order.</summary>
        public long Converted { get; set; }
    }

    /// <summary>Retains an explicit typed nullable/string composite index key.</summary>
    public readonly record struct CompositeKey
    {
        /// <summary>Creates a key from its explicit mapped components.</summary>
        /// <param name="rank">The nullable first component.</param>
        /// <param name="label">The second component.</param>
        public CompositeKey(
            long? rank,
            string label
        )
        {
            Rank = rank;
            Label = label;
        }

        /// <summary>Gets the nullable first component.</summary>
        public long? Rank { get; }

        /// <summary>Gets the second component.</summary>
        public string Label { get; }
    }
}
