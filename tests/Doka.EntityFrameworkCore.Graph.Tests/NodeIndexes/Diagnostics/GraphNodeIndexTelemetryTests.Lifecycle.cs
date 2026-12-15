namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexTelemetryTests
{
    private static readonly string[] s_lifecycleNames =
    [
        "graph.index.refresh",
        "graph.index.open",
        "graph.index.refresh",
        "graph.index.retire",
        "graph.index.drop",
    ];

    /// <summary>Both public index facades report their real protected lifecycle without child observations.</summary>
    /// <param name="ordered">Whether to execute the ordered or spatial facade.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrderedIndex_PublicLifecycle_HasBoundedNamesAndOneCounterPerOperation(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await IndexDatabase.CreateAsync(cancellationToken);
        using var listener = new GraphTelemetryProbe();

        // Act
        if (ordered)
        {
            var access = database.Scope.OrderedIndex<long>("private-ordered-payload");
            Guid retired;

            using (await access.RefreshAsync(cancellationToken))
            using (var alias = await access.OpenAsync(cancellationToken))
            {
                retired = alias.Generation;
            }

            using (await access.RefreshAsync(cancellationToken))
            {
                await access.RetireAsync(retired, cancellationToken);
            }

            await access.DropAsync(cancellationToken);
        }
        else
        {
            var access = database.Scope.KdIndex("private-spatial-payload");
            Guid retired;

            using (await access.RefreshAsync(cancellationToken))
            using (var alias = await access.OpenAsync(cancellationToken))
            {
                retired = alias.Generation;
            }

            using (await access.RefreshAsync(cancellationToken))
            {
                await access.RetireAsync(retired, cancellationToken);
            }

            await access.DropAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(s_lifecycleNames, listener.Activities.Select(activity => activity.OperationName));
        Assert.Equal(5, listener.Measurements.Count(item => item.Name == GraphTelemetry.OperationsInstrumentName));
        Assert.All(
            listener.Activities,
            activity =>
            {
                Assert.Equal("sqlite", activity.GetTagItem("graph.provider"));
                Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
                Assert.Equal(ActivityStatusCode.Ok, activity.Status);
            });

        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>Missing initialization is observed without exporting definition or index names.</summary>
    /// <param name="ordered">Whether to open the ordered or spatial facade.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAsync_UninitializedPublic_OpenReportsItsActualFailure(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await IndexDatabase.CreateAsync(cancellationToken);
        using var listener = new GraphTelemetryProbe();

        // Act
        var failure = ordered
            ? await Record.ExceptionAsync(() => database
                .Scope
                .OrderedIndex<long>("private-ordered-payload")
                .OpenAsync(cancellationToken))
            : await Record.ExceptionAsync(() => database
                .Scope
                .KdIndex("private-spatial-payload")
                .OpenAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.index.open", activity.OperationName);
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Null(activity.StatusDescription);
        Assert.Empty(activity.Events);
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        AssertPrivateTagsAbsent(listener);
    }

    /// <summary>An explicit process index uses the same observable public refresh/open contract.</summary>
    [Fact]
    public async Task RefreshAsync_ProcessLifecycle_UsesItsOwnLogicalObservation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await IndexDatabase.CreateAsync(cancellationToken);
        using var listener = new GraphTelemetryProbe();
        var access = database.Scope.KdIndex("private-process-payload");

        // Act
        using var first = await access.RefreshAsync(cancellationToken);
        using var current = await access.OpenAsync(cancellationToken);

        // Assert
        Assert.Equal(first.Generation, current.Generation);
        Assert.Equal(s_lifecycleNames.Take(2), listener.Activities.Select(activity => activity.OperationName));
        Assert.Equal(2, listener.Measurements.Count(item => item.Name == GraphTelemetry.OperationsInstrumentName));
        AssertPrivateTagsAbsent(listener);
    }

    // WHY: Releasing it runs database I/O (ending the transaction and closing the context), which this code performs
    // only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class IndexDatabase : IAsyncDisposable
    {
        private readonly IndexContext _context;
        private readonly IDbContextTransaction _transaction;

        private IndexDatabase(
            IndexContext context,
            IDbContextTransaction transaction
        )
        {
            _context = context;
            _transaction = transaction;
        }

        internal GraphScope<long, long, SimpleEdgeKey<long>> Scope => _context
            .Graph<IndexGraph>()
            .InGraph(7L);

        public async ValueTask DisposeAsync()
        {
            // WHY: Fixture ownership drains both resources even when the transaction cleanup independently fails.
            var failure = await GraphReadCleanup.CaptureAsync(_transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(_context, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<IndexDatabase> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var options = new DbContextOptionsBuilder<IndexContext>().UseSqlite(
                    "Data Source=:memory:",
                    provider => provider.UseGraphs())
                .Options;

            var context = new IndexContext(options);

            try
            {
                await context.Database.OpenConnectionAsync(cancellationToken);
                await context.Database.EnsureCreatedAsync(cancellationToken);
                context.AddRange(
                    new IndexNode
                    {
                        Id = 1,
                        X = 0,
                        Y = 0,
                        Priority = 9,
                    },
                    new IndexNode
                    {
                        Id = 2,
                        X = 1,
                        Y = 1,
                        Priority = 9,
                    });

                await context.SaveChangesAsync(cancellationToken);
                context.ChangeTracker.Clear();
                var transaction = await context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

                return new IndexDatabase(context, transaction);
            }
            catch
            {
                await context.DisposeAsync();

                throw;
            }
        }
    }

    private sealed class IndexContext : DbContext
    {
        internal IndexContext(
            DbContextOptions<IndexContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<IndexNode>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<IndexNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<IndexGraph>(graph =>
            {
                graph
                    .HasIdentity("private-definition-payload")
                    .FixedInstance(7L)
                    .IsDirected();

                graph.Nodes<IndexNode>(node =>
                {
                    node.HasNodeKey(row => row.Id);
                    node.HasKdIndex(
                        "private-spatial-payload",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X)
                            .Axis(row => row.Y));

                    node.HasKdIndex(
                        "private-process-payload",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X)
                            .Axis(row => row.Y));

                    node.HasOrderedIndex<long>(
                        "private-ordered-payload",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Priority));
                });
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IndexGraph : GraphAccess<long, long>;

    // WHY: These seed-only rows stay immutable during observation; init accessors preserve EF materialization.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IndexNode
    {
        public long Id { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public long Priority { get; init; }
    }
}
