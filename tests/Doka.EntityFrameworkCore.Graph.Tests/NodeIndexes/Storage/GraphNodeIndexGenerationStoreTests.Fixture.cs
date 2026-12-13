namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            SqliteConnection connection,
            StorageContext context,
            IDbContextTransaction transaction,
            GraphBinding binding,
            GraphRelationalReadSession session,
            GraphNodeIndexDescriptor index
        )
        {
            Connection = connection;
            Context = context;
            Transaction = transaction;
            Binding = binding;
            Session = session;
            Index = index;
            Tables = index.Tables!;
            Store = new GraphNodeIndexGenerationStore<long>(binding, index, GraphInstanceKey.Of(1), session);
        }

        internal SqliteConnection Connection { get; }
        internal StorageContext Context { get; }
        internal IDbContextTransaction Transaction { get; }
        internal GraphBinding Binding { get; }
        internal GraphRelationalReadSession Session { get; }
        internal GraphNodeIndexDescriptor Index { get; }
        internal GraphNodeIndexTables Tables { get; }
        internal GraphNodeIndexGenerationStore<long> Store { get; }

        public async ValueTask DisposeAsync()
        {
            // WHY: Test cleanup attempts every owner without cancellation and preserves independent failures.
            var failure = await GraphReadCleanup.CaptureAsync(Session, null);
            failure = await GraphReadCleanup.CaptureAsync(Transaction, failure);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(Connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static Task<Fixture> CreateAsync(
            CancellationToken cancellationToken
        ) => CreateAsync(new GraphQueryOptions(), cancellationToken);

        internal static async Task<Fixture> CreateAsync(
            GraphQueryOptions options,
            CancellationToken cancellationToken,
            params IInterceptor[] interceptors
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var context = new StorageContext(
                new DbContextOptionsBuilder<StorageContext>()
                    .AddInterceptors(interceptors)
                    .UseSqlite(connection, provider => provider.UseGraphs())
                    .Options);

            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.AddRange(new Scope { Id = 1 }, new Scope { Id = 2 });
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var binding = GraphBinding.Create(context, typeof(StorageGraph));
            var observations = interceptors.Length == 0
                ? null
                : new GraphExecutionObservations();

            var execution = new GraphExecutionScope(options, null, observations, cancellationToken);
            var session = await SqliteGraphReadPlatform.Instance
                .OpenSessionAsync(binding, execution, cancellationToken);

            session.BindMutationBoundary(new TestBoundary());
            var index = binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == "spatial");

            return new Fixture(connection, context, transaction, binding, session, index);
        }
    }
}
