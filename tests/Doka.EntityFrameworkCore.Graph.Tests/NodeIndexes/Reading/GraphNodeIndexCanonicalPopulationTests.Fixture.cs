namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexCanonicalPopulationTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly IDbContextTransaction _transaction;

        private Fixture(
            SqliteConnection connection,
            PopulationContext context,
            IDbContextTransaction transaction,
            SourceCommands commands
        )
        {
            _connection = connection;
            Context = context;
            _transaction = transaction;
            Commands = commands;
        }

        internal PopulationContext Context { get; }
        internal SourceCommands Commands { get; }

        public async ValueTask DisposeAsync()
        {
            // WHY: Every independently owned native resource closes even after a forward operation is canceled.
            var failure = await GraphReadCleanup.CaptureAsync(_transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<Fixture> CreateAsync(
            bool database,
            string otherKey,
            bool member,
            bool indexed,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var commands = new SourceCommands();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseGraphs())
                .AddInterceptors(commands)
                .Options;

            PopulationContext context = database
                ? new DatabaseContext(options)
                : new ProcessContext(options);

            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Add(new Instance { Id = 1 });
            context.Add(
                new FirstNode
                {
                    GraphId = 1,
                    Id = "A",
                    X = 1,
                    Rank = 10,
                });

            context.Add(
                new SecondNode
                {
                    GraphId = 1,
                    Id = otherKey,
                    X = 99,
                    Rank = 90,
                    Member = member,
                    Indexed = indexed,
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            return new Fixture(connection, context, transaction, commands);
        }
    }

    private sealed class SourceCommands : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal int SourceReads { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && command.CommandText.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
                && (command.CommandText.Contains("\"X\"", StringComparison.Ordinal)
                    || command.CommandText.Contains("\"Rank\"", StringComparison.Ordinal)))
            {
                SourceReads++;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Preserves the shared complete node-key type across independent node populations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PopulationGraph : GraphAccess<int, string>;

    /// <summary>Maps independent native NOCASE identities and deliberately incompatible index claims.</summary>
    public abstract class PopulationContext : DbContext
    {
        /// <summary>Uses the fixture-owned connection.</summary>
        protected PopulationContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the explicitly chosen storage profile.</summary>
        protected abstract GraphNodeIndexStorage Storage { get; }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<FirstNode>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<FirstNode>()
                .Property(row => row.Id)
                .UseCollation("NOCASE");

            modelBuilder
                .Entity<SecondNode>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<SecondNode>()
                .Property(row => row.Id)
                .UseCollation("NOCASE");

            modelBuilder.HasGraph<PopulationGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<FirstNode>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    source.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X));

                    source.HasOrderedIndex<long>(
                        "ordered",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Rank));
                });

                graph.Nodes<SecondNode>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .WhereSource(row => row.Member);

                    source.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Where(row => row.Indexed)
                            .Axis(row => row.X));

                    source.HasOrderedIndex<long>(
                        "ordered",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Where(row => row.Indexed)
                            .Key(row => row.Rank));
                });
            });
        }
    }

    private sealed class ProcessContext : PopulationContext
    {
        internal ProcessContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
    }

    private sealed class DatabaseContext : PopulationContext
    {
        internal DatabaseContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
    }

    /// <summary>Supplies one explicit graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets its complete graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies the preferred physical node population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FirstNode
    {
        /// <summary>Gets or sets the complete graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets a natively compared node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the spatial claim.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the ordered claim.</summary>
        public long Rank { get; set; }
    }

    /// <summary>Supplies an independent physical population that can claim the same native node identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SecondNode
    {
        /// <summary>Gets or sets the complete graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets a natively compared node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the spatial claim.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the ordered claim.</summary>
        public long Rank { get; set; }

        /// <summary>Gets or sets graph source membership.</summary>
        public bool Member { get; set; }

        /// <summary>Gets or sets optional index participation.</summary>
        public bool Indexed { get; set; }
    }
}
