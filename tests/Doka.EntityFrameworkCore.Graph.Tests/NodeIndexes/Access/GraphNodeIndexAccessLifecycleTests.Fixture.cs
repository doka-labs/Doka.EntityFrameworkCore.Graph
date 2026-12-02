namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private Fixture(
            SqliteConnection connection,
            AccessContext context,
            IDbContextTransaction transaction,
            CaptureCancellation cancellation
        )
        {
            _connection = connection;
            Context = context;
            Transaction = transaction;
            Cancellation = cancellation;
        }

        internal AccessContext Context { get; }
        internal IDbContextTransaction Transaction { get; }
        internal CaptureCancellation Cancellation { get; }

        internal GraphScope<int, long, SimpleEdgeKey<long>> Graph => Context
            .Graph<AccessGraph>()
            .InGraph(1);

        internal GraphKdIndexAccess<int, long> Kd => Graph.KdIndex("spatial");
        internal GraphOrderedIndexAccess<int, long, long> Ordered => Graph.OrderedIndex<long>("ordered");

        public async ValueTask DisposeAsync()
        {
            // WHY: Cleanup remains independent of the canceled capture token and closes every owned resource.
            var failure = await GraphReadCleanup.CaptureAsync(Transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<Fixture> CreateAsync(
            bool database,
            bool synchronous,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var cancellation = new CaptureCancellation();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseGraphs())
                .AddInterceptors(cancellation)
                .Options;

            AccessContext context = (database, synchronous) switch
            {
                (false, false) => new ProcessFixedContext(options),
                (false, true) => new ProcessSynchronousContext(options),
                (true, false) => new DatabaseFixedContext(options),
                (true, true) => new DatabaseSynchronousContext(options),
            };

            await context.Database.EnsureCreatedAsync(cancellationToken);
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            context.Add(new Instance { Id = 1 });
            context.AddRange(
                new Node
                {
                    GraphId = 1,
                    Id = 1,
                    X = 0,
                    Y = 0,
                    Rank = 20,
                    Active = true,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 2,
                    X = 10,
                    Y = 10,
                    Rank = 10,
                    Active = true,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 3,
                    X = 3,
                    Y = 3,
                    Rank = 30,
                    Active = false,
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();

            return new Fixture(connection, context, transaction, cancellation);
        }

        internal async Task ChangeAsync(
            CancellationToken cancellationToken
        )
        {
            var rows = await Context
                .Set<Node>()
                .OrderBy(row => row.Id)
                .ToArrayAsync(cancellationToken);

            rows[0].X = 50;
            rows[0].Y = 50;
            rows[0].Rank = 5;
            rows[1].Active = false;
            rows[2].Active = true;
            await Context.SaveChangesAsync(cancellationToken);
            Context.ChangeTracker.Clear();
        }
    }

    private sealed class CaptureCancellation : DbCommandInterceptor
    {
        internal CancellationTokenSource? NextCapture { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (NextCapture is { } cancellation
                && command.CommandText.Contains("\"Nodes\"", StringComparison.Ordinal)
                && (command.CommandText.Contains("\"X\"", StringComparison.Ordinal)
                    || command.CommandText.Contains("\"Rank\"", StringComparison.Ordinal)))
            {
                NextCapture = null;
                cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Uses one complete graph address for the genuine public-access lifecycle probes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AccessGraph : GraphAccess<int, long>;

    /// <summary>Shares fixture roles while keeping each storage/visibility model independently cached.</summary>
    public abstract class AccessContext : DbContext
    {
        /// <summary>Uses the externally owned SQLite connection and capture interceptor.</summary>
        protected AccessContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the explicitly selected storage profile.</summary>
        protected abstract GraphNodeIndexStorage Storage { get; }

        /// <summary>Gets the explicitly selected change-visibility profile.</summary>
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
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Node>()
                .ToTable("Nodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder.HasGraph<AccessGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(instance => instance.HasGraphKey(row => row.Id));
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

                    node.HasOrderedIndex<long>(
                        "ordered",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(Visibility)
                            .Where(row => row.Active)
                            .Key(row => row.Rank));
                });
            });
        }
    }

    private sealed class ProcessFixedContext : AccessContext
    {
        internal ProcessFixedContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Fixed;
    }

    private sealed class ProcessSynchronousContext : AccessContext
    {
        internal ProcessSynchronousContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Synchronous;
    }

    private sealed class DatabaseFixedContext : AccessContext
    {
        internal DatabaseFixedContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Fixed;
    }

    private sealed class DatabaseSynchronousContext : AccessContext
    {
        internal DatabaseSynchronousContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Synchronous;
    }

    /// <summary>Owns one real mapped graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies mutable source values independently of captured index generations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first Cartesian coordinate.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the second Cartesian coordinate.</summary>
        public double Y { get; set; }

        /// <summary>Gets or sets the ordered scalar key.</summary>
        public long Rank { get; set; }

        /// <summary>Gets or sets declared index membership.</summary>
        public bool Active { get; set; }
    }
}
