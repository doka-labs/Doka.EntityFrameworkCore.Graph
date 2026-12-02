namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    private static readonly GraphData<DirectValues> s_directValues = new("direct-values");

    /// <summary>Actual public SQL node insertion publishes both active optional index kinds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnsureAsync_DirectNodeCreation_UpdatesActiveIndexes(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        await fixture.ActivateAsync(cancellationToken);

        // Act
        var receipt = await fixture
            .Graph
            .Mutations()
            .Node(4)
            .WithData(s_directValues)
            .EnsureAsync(new DirectValues(1, 1, 15, true), cancellationToken);

        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var spatialKeys = await KdKeysAsync(kd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered, cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(new long[] { 1, 4, 2 }, spatialKeys);
        Assert.Equal(new long[] { 2, 4, 1 }, orderedKeys);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Actual public SQL node removal cannot leave the removed reference in either live index.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveAsync_DirectNodeRemoval_UpdatesActiveIndexes(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        await fixture.ActivateAsync(cancellationToken);

        // Act
        var receipt = await fixture
            .Graph
            .Mutations()
            .Node(1)
            .RemoveAsync(cancellationToken);

        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var spatialKeys = await KdKeysAsync(kd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered, cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(new long[] { 2 }, spatialKeys);
        Assert.Equal(new long[] { 2 }, orderedKeys);
    }

    /// <summary>Mapped direct coordinate, order and predicate writes use persisted source values.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ReplaceAsync_DirectNodeData_UpdatesActiveIndexes(
        bool database,
        bool active
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        await fixture.ActivateAsync(cancellationToken);
        long[] expectedSpatialKeys = active
            ? [2, 1]
            : [2];

        long[] expectedOrderedKeys = active
            ? [1, 2]
            : [2];

        // Act
        var receipt = await fixture
            .Graph
            .Mutations()
            .Node(1)
            .WithData(s_directValues)
            .ReplaceAsync(new DirectValues(50, 50, 5, active), cancellationToken);

        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var spatialKeys = await KdKeysAsync(kd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(expectedSpatialKeys, spatialKeys);

        Assert.Equal(expectedOrderedKeys, orderedKeys);
    }

    /// <summary>Clearing only relationships does not rebuild either node-index generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearEdgesAsync_EdgeOnly_ClearDoesNotPublishNodeIndexes(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        using var beforeKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var beforeOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);

        // Act
        _ = await fixture
            .Graph
            .Mutations()
            .Instance
            .ClearEdgesAsync(cancellationToken);

        using var afterKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var afterOrdered = await fixture.Ordered.OpenAsync(cancellationToken);

        // Assert
        Assert.Equal(beforeKd.Generation, afterKd.Generation);
        Assert.Equal(beforeOrdered.Generation, afterOrdered.Generation);
    }

    /// <summary>Ending a graph retires every owned index table after the final node withdrawal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndAsync_DirectInstance_EndRetiresActiveIndexes(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        await fixture.ActivateAsync(cancellationToken);
        var definition = GraphModelMapping.Get(fixture.Context.Model, typeof(AccessGraph));

        // Act
        _ = await fixture
            .Graph
            .Mutations()
            .Instance
            .EndAsync(cancellationToken);

        List<long> counts = [];

        foreach (var entity in definition.NodeIndexes.SelectMany(index => index.StorageEntities(fixture.Context.Model)))
        {
            counts.Add(
                await fixture
                    .Context
                    .Set<Dictionary<string, object>>(entity.Name)
                    .LongCountAsync(cancellationToken));
        }

        var nodes = await fixture
            .Context
            .Set<Node>()
            .LongCountAsync(cancellationToken);

        var instances = await fixture
            .Context
            .Set<Instance>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.All(counts, count => Assert.Equal(0, count));
        Assert.Equal(0, nodes);
        Assert.Equal(0, instances);
    }

    /// <summary>Host savepoint rollback cannot expose a newer process generation over older database rows.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_DirectMutationSavepointRollback_RestoresCurrentIndexView(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await DirectFixture.CreateAsync(database, cancellationToken);
        await fixture.ActivateAsync(cancellationToken);
        await fixture.Transaction.CreateSavepointAsync("before_direct", cancellationToken);

        // Act
        _ = await fixture
            .Graph
            .Mutations()
            .Node(1)
            .WithData(s_directValues)
            .ReplaceAsync(new DirectValues(50, 50, 5, false), cancellationToken);

        await fixture.Transaction.RollbackToSavepointAsync("before_direct", cancellationToken);
        using var kd = await fixture.Kd.OpenAsync(cancellationToken);
        using var ordered = await fixture.Ordered.OpenAsync(cancellationToken);
        var spatialKeys = await KdKeysAsync(kd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(ordered, cancellationToken);

        // Assert
        Assert.Equal(s_initialKd, spatialKeys);
        Assert.Equal(s_initialOrdered, orderedKeys);
    }

    /// <summary>Provides all required nonstructural values independently of the Host entity type.</summary>
    /// <param name="X">The first coordinate.</param>
    /// <param name="Y">The second coordinate.</param>
    /// <param name="Rank">The order key.</param>
    /// <param name="Active">The index-membership condition.</param>
    public sealed record DirectValues(
        double X,
        double Y,
        long Rank,
        bool Active
    );

    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class DirectFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private DirectFixture(
            SqliteConnection connection,
            AccessContext context,
            IDbContextTransaction transaction
        )
        {
            _connection = connection;
            Context = context;
            Transaction = transaction;
        }

        internal AccessContext Context { get; }
        internal IDbContextTransaction Transaction { get; }

        internal GraphScope<int, long, SimpleEdgeKey<long>> Graph => Context
            .Graph<AccessGraph>()
            .InGraph(1);

        internal GraphKdIndexAccess<int, long> Kd => Graph.KdIndex("spatial");
        internal GraphOrderedIndexAccess<int, long, long> Ordered => Graph.OrderedIndex<long>("ordered");

        public async ValueTask DisposeAsync()
        {
            // WHY: Cleanup must close the native resources independently of operation cancellation.
            var failure = await GraphReadCleanup.CaptureAsync(Transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<DirectFixture> CreateAsync(
            bool database,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var options = new DbContextOptionsBuilder().UseSqlite(connection, provider => provider.UseGraphs())
                .Options;

            AccessContext context = database
                ? new DirectDatabaseContext(options)
                : new DirectProcessContext(options);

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
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();

            return new DirectFixture(connection, context, transaction);
        }

        internal async Task ActivateAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: These setup readers are not under test; release their pins before any destructive mutation.
            using var kd = await Kd.RefreshAsync(cancellationToken);
            using var ordered = await Ordered.RefreshAsync(cancellationToken);
        }
    }

    private abstract class DirectContext : AccessContext
    {
        protected DirectContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Synchronous;

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasGraph<AccessGraph>(graph =>
            {
                graph.Instances<Instance>(instance => instance.GraphOwned());
                graph.Nodes<Node>(node => node.HasData(
                    s_directValues,
                    data => data
                        .Map(value => value.X, row => row.X)
                        .Map(value => value.Y, row => row.Y)
                        .Map(value => value.Rank, row => row.Rank)
                        .Map(value => value.Active, row => row.Active)));
            });
        }
    }

    private sealed class DirectProcessContext : DirectContext
    {
        internal DirectProcessContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
    }

    private sealed class DirectDatabaseContext : DirectContext
    {
        internal DirectDatabaseContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
    }
}
