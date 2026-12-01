namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexOperandQualificationTests
{
    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly IDbContextTransaction _transaction;

        private Fixture(
            SqliteConnection connection,
            OperandContext context,
            IDbContextTransaction transaction
        )
        {
            _connection = connection;
            Context = context;
            _transaction = transaction;
        }

        private OperandContext Context { get; }

        internal GraphScope<int, long, SimpleEdgeKey<long>> Graph => Context
            .Graph<OperandGraph>()
            .InGraph(1);

        public async ValueTask DisposeAsync()
        {
            // WHY: Native cleanup remains independent of canceled forward operands and closes every owned resource.
            var failure = await GraphReadCleanup.CaptureAsync(_transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static OperandContext CreateContext(
            SqliteConnection connection,
            bool database
        )
        {
            var options = new DbContextOptionsBuilder().UseSqlite(connection, provider => provider.UseGraphs())
                .Options;

            return database
                ? new DatabaseContext(options)
                : new ProcessContext(options);
        }

        internal static async Task<Fixture> CreateAsync(
            bool database,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var context = CreateContext(connection, database);
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Add(new Instance { Id = 1 });
            context.AddRange(Node.Create(1, -2), Node.Create(2, 2), Node.Create(3, 10));
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            return new Fixture(connection, context, transaction);
        }
    }

    /// <summary>Binds the fixture's complete node and graph identity types.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OperandGraph : GraphAccess<int, long>;

    /// <summary>Maps explicit scalar profiles through the actual SQLite provider.</summary>
    public abstract class OperandContext : DbContext
    {
        /// <summary>Uses the fixture-owned native connection.</summary>
        protected OperandContext(
            DbContextOptions options
        ) : base(options) { }

        /// <summary>Gets the explicitly selected storage mode.</summary>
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
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property(row => row.EncodedValue)
                .HasConversion<string>();

            modelBuilder.HasGraph<OperandGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    source.HasOrderedIndex<double>(
                        "double",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.FloatingValue));

                    source.HasOrderedIndex<float>(
                        "single",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.SmallFloatingValue));

                    source.HasOrderedIndex<double?>(
                        "nullable-double",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OptionalValue)
                            .Nulls(GraphNodeIndexNullOrder.First));

                    source.HasOrderedIndex<float?>(
                        "nullable-single",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.SmallOptionalValue)
                            .Nulls(GraphNodeIndexNullOrder.First));

                    source.HasOrderedIndex<double>(
                        "converted",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.EncodedValue));

                    source.HasOrderedIndex<decimal>(
                        "decimal",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Cost));

                    source.HasOrderedIndex<DateTimeOffset>(
                        "offset",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OffsetValue));

                    source.HasOrderedIndex<TimeSpan>(
                        "duration",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.DurationValue));

                    source.HasOrderedIndex<ulong>(
                        "unsigned",
                        index => index
                            .UseStorage(Storage)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.UnsignedValue));
                });
            });
        }
    }

    private sealed class ProcessContext : OperandContext
    {
        internal ProcessContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
    }

    private sealed class DatabaseContext : OperandContext
    {
        internal DatabaseContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
    }

    /// <summary>Supplies one mapped graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets its complete graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies native scalar representations and one deliberate converter.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the complete node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the ordinary floating sort operand.</summary>
        public double FloatingValue { get; set; }

        /// <summary>Gets or sets the narrower floating sort operand.</summary>
        public float SmallFloatingValue { get; set; }

        /// <summary>Gets or sets a floating value with explicitly ordered null.</summary>
        public double? OptionalValue { get; set; }

        /// <summary>Gets or sets a narrower floating value with explicitly ordered null.</summary>
        public float? SmallOptionalValue { get; set; }

        /// <summary>Gets or sets a value deliberately converted to native text.</summary>
        public double EncodedValue { get; set; }

        /// <summary>Gets or sets an exact decimal value.</summary>
        public decimal Cost { get; set; }

        /// <summary>Gets or sets a native unsupported offset-clock ordering value.</summary>
        public DateTimeOffset OffsetValue { get; set; }

        /// <summary>Gets or sets a native unsupported duration ordering value.</summary>
        public TimeSpan DurationValue { get; set; }

        /// <summary>Gets or sets a native unsupported unsigned ordering value.</summary>
        public ulong UnsignedValue { get; set; }

        /// <summary>Creates a finite stored population before testing caller-supplied boundaries.</summary>
        public static Node Create(
            long id,
            int value
        ) => new()
        {
            GraphId = 1,
            Id = id,
            FloatingValue = value,
            SmallFloatingValue = value,
            OptionalValue = id is 1
                ? null
                : value,
            SmallOptionalValue = id is 1
                ? null
                : value,
            EncodedValue = value,
            Cost = value,
            OffsetValue = DateTimeOffset.UnixEpoch.AddSeconds(id),
            DurationValue = TimeSpan.FromSeconds(id),
            UnsignedValue = (ulong)id,
        };
    }
}
