namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexTests
{
    private static readonly GraphData<Values> s_values = new("index-values");

    private async Task<OwnedFixture> CreateAsync(
        string target,
        bool database,
        bool synchronous,
        CancellationToken cancellationToken
    )
    {
        var store = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var context = store.CreateContext<IndexContext>(options => (database, synchronous) switch
        {
            (false, false) => new ProcessFixedContext(options),
            (false, true) => new ProcessSynchronousContext(options),
            (true, false) => new DatabaseFixedContext(options),
            (true, true) => new DatabaseSynchronousContext(options),
        });

        try
        {
            await context.Database.EnsureCreatedAsync(cancellationToken);
            var transaction = await context.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken);

            context.AddRange(new Instance { Id = 1 }, new Instance { Id = 2 });
            context.AddRange(
                new Node
                {
                    GraphId = 1,
                    Id = 1,
                    X = 0,
                    Y = 0,
                    Rank = null,
                    Group = 1,
                    Active = true,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 2,
                    X = 3,
                    Y = 4,
                    Rank = 10,
                    Group = 1,
                    Active = true,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 3,
                    X = 0,
                    Y = 5,
                    Rank = 10,
                    Group = 1,
                    Active = true,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 4,
                    X = 1,
                    Y = 1,
                    Rank = 5,
                    Group = 1,
                    Active = false,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 5,
                    X = 20,
                    Y = 20,
                    Rank = 20,
                    Group = 1,
                    Active = true,
                },
                new Node
                {
                    GraphId = 2,
                    Id = 1,
                    X = 0,
                    Y = 0,
                    Rank = 0,
                    Group = 1,
                    Active = true,
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();

            return new OwnedFixture(store, context, transaction);
        }
        catch (Exception failure)
        {
            // WHY: Releasing a partial fixture must retain the originating setup failure.
            var retained = await GraphReadCleanup.CaptureAsync(context, failure);
            retained = await GraphReadCleanup.CaptureAsync(store, retained);
            GraphReadCleanup.Throw(retained);

            throw;
        }
    }

    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and database), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class OwnedFixture : IAsyncDisposable
    {
        private readonly ProviderDatabase _database;

        internal OwnedFixture(
            ProviderDatabase database,
            IndexContext context,
            IDbContextTransaction transaction
        )
        {
            _database = database;
            Context = context;
            Transaction = transaction;
        }

        internal IndexContext Context { get; }
        internal IDbContextTransaction Transaction { get; }

        internal GraphScope<int, long, SimpleEdgeKey<long>> Graph => Context
            .Graph<IndexGraph>()
            .InGraph(1);

        internal GraphKdIndexAccess<int, long> Kd => Graph.KdIndex("spatial");
        internal GraphOrderedIndexAccess<int, long, SortKey> Ordered => Graph.OrderedIndex<SortKey>("ordered");

        public async ValueTask DisposeAsync()
        {
            // WHY: Cleanup cannot inherit cancellation from a failed index operation.
            var failure = await GraphReadCleanup.CaptureAsync(Transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_database, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal async Task ChangeAsync(
            CancellationToken cancellationToken
        )
        {
            var rows = await Context
                .Set<Node>()
                .Where(row => row.GraphId == 1)
                .OrderBy(row => row.Id)
                .ToArrayAsync(cancellationToken);

            rows[0].X = 50;
            rows[0].Y = 50;
            rows[0].Rank = 30;
            rows[1].Active = false;
            rows[3].Active = true;
            await Context.SaveChangesAsync(cancellationToken);
            Context.ChangeTracker.Clear();
        }
    }

    /// <summary>Identifies the independent public index consumer graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndexGraph : GraphAccess<int, long>;

    /// <summary>Captures a nullable composite sort key independently of Host entity ownership.</summary>
    public readonly record struct SortKey
    {
        /// <summary>Creates the two ordered components.</summary>
        public SortKey(
            long? rank,
            int group
        )
        {
            Rank = rank;
            Group = group;
        }

        /// <summary>Gets the explicitly nullable primary component.</summary>
        public long? Rank { get; }

        /// <summary>Gets the secondary component.</summary>
        public int Group { get; }
    }

    /// <summary>Maps one isolated native model for each explicit index storage and visibility profile.</summary>
    public abstract class IndexContext : DbContext
    {
        /// <summary>Uses the existing provider fixture's native options.</summary>
        protected IndexContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the explicit storage profile.</summary>
        protected abstract GraphNodeIndexStorage Storage { get; }

        /// <summary>Gets the explicit visibility profile.</summary>
        protected abstract GraphNodeIndexVisibility Visibility { get; }

        /// <inheritdoc />
        public override Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default
        ) => this.SaveGraphHostChangesAsync(
            innerCancellationToken => base.SaveChangesAsync(acceptAllChangesOnSuccess, innerCancellationToken),
            cancellationToken);

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .ToTable("IndexInstances")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Instance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var nodes = modelBuilder
                .Entity<Node>()
                .ToTable("IndexNodes");

            nodes.HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var shape = GraphKey.Components(
                (SortKey key) => new
                {
                    key.Rank,
                    key.Group,
                },
                parts => new SortKey(parts.Rank, parts.Group));

            modelBuilder.HasGraph<IndexGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .GraphOwned());

                graph.Nodes<Node>(node =>
                {
                    node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    node.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(Visibility)
                            .Where(row => row.Active)
                            .Axis(row => row.X)
                            .Axis(row => row.Y));

                    node.HasOrderedIndex<SortKey>(
                        "ordered",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(Visibility)
                            .Where(row => row.Active)
                            .Key(
                                shape,
                                row => new
                                {
                                    row.Rank,
                                    row.Group,
                                })
                            .Nulls(GraphNodeIndexNullOrder.First));

                    node.HasData(
                        s_values,
                        data => data
                            .Map(value => value.X, row => row.X)
                            .Map(value => value.Y, row => row.Y)
                            .Map(value => value.Rank, row => row.Rank)
                            .Map(value => value.Group, row => row.Group)
                            .Map(value => value.Active, row => row.Active));
                });
            });
        }
    }

    private sealed class ProcessFixedContext : IndexContext
    {
        internal ProcessFixedContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Fixed;
    }

    private sealed class ProcessSynchronousContext : IndexContext
    {
        internal ProcessSynchronousContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Synchronous;
    }

    private sealed class DatabaseFixedContext : IndexContext
    {
        internal DatabaseFixedContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Fixed;
    }

    private sealed class DatabaseSynchronousContext : IndexContext
    {
        internal DatabaseSynchronousContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Synchronous;
    }

    /// <summary>Supplies a complete graph-instance key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies the original native identity, coordinates, composite order and membership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the complete node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first coordinate.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the second coordinate.</summary>
        public double Y { get; set; }

        /// <summary>Gets or sets the nullable first sort component.</summary>
        public long? Rank { get; set; }

        /// <summary>Gets or sets the second sort component.</summary>
        public int Group { get; set; }

        /// <summary>Gets or sets declared membership.</summary>
        public bool Active { get; set; }
    }

    /// <summary>Supplies direct public Graph mutation values without constructing a Host entity.</summary>
    public sealed class Values
    {
        /// <summary>Captures the complete selected payload.</summary>
        public Values(
            double x,
            double y,
            long? rank,
            int group,
            bool active
        )
        {
            X = x;
            Y = y;
            Rank = rank;
            Group = group;
            Active = active;
        }

        /// <summary>Gets the first coordinate.</summary>
        public double X { get; }

        /// <summary>Gets the second coordinate.</summary>
        public double Y { get; }

        /// <summary>Gets the primary order component.</summary>
        public long? Rank { get; }

        /// <summary>Gets the secondary order component.</summary>
        public int Group { get; }

        /// <summary>Gets declared membership.</summary>
        public bool Active { get; }
    }
}
