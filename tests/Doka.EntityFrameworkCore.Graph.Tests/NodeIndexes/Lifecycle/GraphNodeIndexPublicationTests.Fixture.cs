namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexPublicationTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly IDisposable _initial;
        private readonly IDbContextTransaction _transaction;

        private Fixture(
            SqliteConnection connection,
            PublicationContext context,
            IDbContextTransaction transaction,
            GraphNodeIndexBinding<int, long> binding,
            IDisposable initial
        )
        {
            _connection = connection;
            Context = context;
            _transaction = transaction;
            Binding = binding;
            _initial = initial;
        }

        internal PublicationContext Context { get; }
        internal GraphNodeIndexBinding<int, long> Binding { get; }
        internal GraphNodeIndexProcessOwner<int, long>.Slot Slot => GraphNodeIndexProcessOwner<int, long>.Get(Binding);

        public async ValueTask DisposeAsync()
        {
            _initial.Dispose();
            var failure = await GraphReadCleanup.CaptureAsync(_transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static Task<Fixture> CreateAsync(
            bool ordered,
            CancellationToken cancellationToken
        ) => CreateAsync(ordered, false, cancellationToken);

        internal static async Task<Fixture> CreateAsync(
            bool ordered,
            bool failingPlatform,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var options = new DbContextOptionsBuilder<PublicationContext>().UseSqlite(connection);

            if (failingPlatform)
            {
                GraphProviderRegistration.Register(
                    options,
                    typeof(SqliteGraphModelPolicy),
                    typeof(DisposalExecutor),
                    typeof(SqliteGraphWorksetModelPolicy),
                    typeof(SqliteGraphReferenceProvider),
                    typeof(SqliteGraphMutationExecutor),
                    typeof(SqliteGraphHostProofRegistration),
                    null);
            }
            else
            {
                options.UseSqlite(connection, provider => provider.UseGraphs());
            }

            var context = new PublicationContext(options.Options);
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Add(new Instance { Id = 1 });
            context.AddRange(
                new Node
                {
                    GraphId = 1,
                    Id = 1,
                    X = 0,
                },
                new Node
                {
                    GraphId = 1,
                    Id = 2,
                    X = 5,
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var graph = context
                .Graph<PublicationGraph>()
                .InGraph(1);

            var initial = ordered
                ? (IDisposable)await graph
                    .OrderedIndex<long>("ordered")
                    .RefreshAsync(cancellationToken)
                : await graph
                    .KdIndex("spatial")
                    .RefreshAsync(cancellationToken);

            var host = GraphBinding.Create(context, typeof(PublicationGraph));
            var binding = new GraphNodeIndexBinding<int, long>(
                new GraphExecutionBinding<int>(host, new GraphReference<int>(host.ReferenceDomain, 1), null),
                ordered
                    ? "ordered"
                    : "spatial",
                ordered
                    ? GraphNodeIndexKind.Ordered
                    : GraphNodeIndexKind.Kd,
                ordered
                    ? typeof(long)
                    : null);

            return new Fixture(connection, context, transaction, binding, initial);
        }
    }

    /// <summary>Defines one complete node identity for publication probes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PublicationGraph : GraphAccess<int, long>;

    /// <summary>Maps both optional process indexes over the same genuine SQLite source.</summary>
    public sealed class PublicationContext : DbContext
    {
        /// <summary>Uses the externally owned SQLite connection.</summary>
        public PublicationContext(
            DbContextOptions<PublicationContext> options
        ) : base(options) { }

        internal bool FailReadDisposal { get; set; }
        internal GraphNodeIndexBinding<int, long>? FaultBinding { get; set; }
        internal object? FailedPublication { get; set; }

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
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder.HasGraph<PublicationGraph>(graph =>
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
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X));

                    node.HasOrderedIndex<long>(
                        "ordered",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Id));
                });
            });
        }
    }

    /// <summary>Anchors the complete mapped graph instance independently of its nodes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Provides one finite coordinate and its complete mapped node address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the node key and ordered value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the spatial coordinate.</summary>
        public double X { get; set; }
    }
}
