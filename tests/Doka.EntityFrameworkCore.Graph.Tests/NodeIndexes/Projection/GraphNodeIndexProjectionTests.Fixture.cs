namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexProjectionTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly IDbContextTransaction _transaction;

        private Fixture(
            SqliteConnection connection,
            ProjectionContext context,
            IDbContextTransaction transaction,
            ReaderGuard guard,
            GraphOrderedIndexSnapshot<int, long, long> ordered,
            GraphKdIndexSnapshot<int, long> spatial
        )
        {
            _connection = connection;
            Context = context;
            _transaction = transaction;
            Guard = guard;
            Ordered = ordered;
            Spatial = spatial;
        }

        internal ProjectionContext Context { get; }
        internal ReaderGuard Guard { get; }
        internal GraphOrderedIndexSnapshot<int, long, long> Ordered { get; }
        internal GraphKdIndexSnapshot<int, long> Spatial { get; }

        public async ValueTask DisposeAsync()
        {
            // WHY: All reader pins and native resources are released even when a query token has been canceled.
            var failure = GraphReadCleanup.Capture(Ordered, null);
            failure = GraphReadCleanup.Capture(Spatial, failure);
            failure = await GraphReadCleanup.CaptureAsync(_transaction, failure);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<Fixture> CreateAsync(
            bool database,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True;Default Timeout=0");
            var guard = new ReaderGuard();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(
                    connection,
                    provider => provider
                        .CommandTimeout(0)
                        .UseGraphs())
                .AddInterceptors(guard)
                .Options;

            ProjectionContext context = database
                ? new DatabaseProjectionContext(options)
                : new ProcessProjectionContext(options);

            IDbContextTransaction? transaction = null;
            GraphOrderedIndexSnapshot<int, long, long>? ordered = null;
            GraphKdIndexSnapshot<int, long>? spatial = null;

            try
            {
                await connection.OpenAsync(cancellationToken);
                await context.Database.EnsureCreatedAsync(cancellationToken);
                transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                context.AddRange(new Scope { Id = 1 }, new Scope { Id = 2 });

                for (var index = 1; index <= 65; index++)
                {
                    context.Add(
                        new Node
                        {
                            GraphId = 1,
                            Id = index,
                            Rank = index,
                            Name = "name" + index,
                            IsVisible = true,
                        });
                }

                await context.SaveChangesAsync(cancellationToken);
                context.ChangeTracker.Clear();
                var graph = context
                    .Graph<ProjectionGraph>()
                    .InGraph(1);

                ordered = await graph
                    .OrderedIndex<long>("rank")
                    .RefreshAsync(cancellationToken);

                spatial = await graph
                    .KdIndex("spatial")
                    .RefreshAsync(cancellationToken);

                guard.Reset();

                return new Fixture(connection, context, transaction, guard, ordered, spatial);
            }
            catch (Exception failure)
            {
                // WHY: Failed setup has no Fixture owner, including cancellation during a real public refresh.
                var cleanup = GraphReadCleanup.Capture(ordered, failure);
                cleanup = GraphReadCleanup.Capture(spatial, cleanup);
                cleanup = await GraphReadCleanup.CaptureAsync(transaction, cleanup);
                cleanup = await GraphReadCleanup.CaptureAsync(context, cleanup);
                cleanup = await GraphReadCleanup.CaptureAsync(connection, cleanup);
                GraphReadCleanup.Throw(cleanup);
                throw;
            }
        }

        internal async Task ChangeHostAsync(
            CancellationToken cancellationToken
        )
        {
            var rows = await Context
                .Set<Node>()
                .Where(row => row.Id <= 5)
                .OrderBy(row => row.Id)
                .ToArrayAsync(cancellationToken);

            rows[0].Name = "updated";
            rows[1].Name = null;
            Context.Remove(rows[2]);
            rows[3].IsVisible = false;
            rows[4].Rank = -1;
            await Context.SaveChangesAsync(cancellationToken);
            Context.ChangeTracker.Clear();
            await Context.Database.ExecuteSqlRawAsync(
                "UPDATE ProjectionNodes SET GraphId = {0} WHERE GraphId = {1} AND Id = {2}",
                new object[] { 2, 1, 6 },
                cancellationToken);

            Guard.Reset();
        }
    }

    private sealed class ReaderGuard : DbCommandInterceptor
    {
        private readonly HashSet<Guid> _readers = [];
        internal int HostBatches { get; private set; }
        internal Exception? CurrentReaderCleanupFailure { get; set; }

        internal void Reset()
        {
            Assert.Empty(_readers);
            HostBatches = 0;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(_readers);

            if (command.CommandText.Contains("FROM \"ProjectionNodes\"", StringComparison.Ordinal))
            {
                HostBatches++;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.True(_readers.Add(eventData.CommandId));

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderClosing(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            CloseReader(command, eventData.CommandId);

            return result;
        }

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            CloseReader(command, eventData.CommandId);

            return ValueTask.FromResult(result);
        }

        private void CloseReader(
            DbCommand command,
            Guid commandId
        )
        {
            _readers.Remove(commandId);

            if (CurrentReaderCleanupFailure is { } failure
                && command.CommandText.Contains("FROM \"ProjectionNodes\"", StringComparison.Ordinal))
            {
                CurrentReaderCleanupFailure = null;
                throw failure;
            }
        }
    }

    /// <summary>Preserves complete typed references in projection consumers.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectionGraph : GraphAccess<int, long>;

    /// <summary>Maps fixed indexes and an ordinary filtered Host population.</summary>
    public abstract class ProjectionContext : DbContext
    {
        /// <summary>Uses the caller-owned native SQLite connection.</summary>
        protected ProjectionContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets this model's explicitly selected storage form.</summary>
        protected abstract GraphNodeIndexStorage Storage { get; }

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
                .ToTable("ProjectionNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .HasQueryFilter(row => row.IsVisible);

            modelBuilder.HasGraph<ProjectionGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Scope>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .HasOrderedIndex<long>(
                        "rank",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Rank)
                            .Where(row => row.Rank >= 0))
                    .HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.Rank)
                            .Where(row => row.Rank >= 0)));
            });
        }
    }

    /// <summary>Provides a separate model cache identity for process storage.</summary>
    public sealed class ProcessProjectionContext : ProjectionContext
    {
        /// <summary>Uses the caller-owned options.</summary>
        public ProcessProjectionContext(
            DbContextOptions options
        ) : base(options) { }

        /// <inheritdoc />
        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
    }

    /// <summary>Provides a separate model cache identity for database storage.</summary>
    public sealed class DatabaseProjectionContext : ProjectionContext
    {
        /// <summary>Uses the caller-owned options.</summary>
        public DatabaseProjectionContext(
            DbContextOptions options
        ) : base(options) { }

        /// <inheritdoc />
        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
    }

    /// <summary>Owns an explicit graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the complete graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies index values separately from current Host payload and visibility.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets both the indexed rank and the spatial coordinate.</summary>
        public long Rank { get; set; }

        /// <summary>Gets or sets a nullable current Host payload.</summary>
        public string? Name { get; set; }

        /// <summary>Gets or sets the ordinary Host query-filter membership.</summary>
        public bool IsVisible { get; set; }
    }
}
