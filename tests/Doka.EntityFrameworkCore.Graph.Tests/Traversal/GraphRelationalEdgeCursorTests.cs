namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphRelationalEdgeCursorTests
{
    private static readonly Guid s_graphId = new("8b0e8f53-0f6a-4c55-9a8e-2d8f61b7a001");

    [Fact]
    public async Task Dispose_OpenCursor_ReleasesItsPositionAndRejectsLaterReads()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Store.CreateAsync(cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        var execution = Execution(cancellationToken);
        var source = new GraphRelationalReadSource<Guid, long, SimpleEdgeKey<long>>(
            store.Request(),
            SqliteGraphReadPlatform.Instance);

        await source.InspectNodeAsync(1, execution, cancellationToken);
        execution.Retain(1);
        var cursor = await source.OpenEdgesAsync(1, GraphTraversalDirection.Forward, execution, cancellationToken);

        using (var batch = await cursor.ReadAsync(cancellationToken))
        {
            Assert.NotNull(batch);
        }

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        execution.Release(1);
        await source.DisposeAsync();

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_UndisposedCursor_ReturnsEveryOutgoingEdgeBeforeEof()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Store.CreateAsync(cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        var execution = Execution(cancellationToken);
        var source = new GraphRelationalReadSource<Guid, long, SimpleEdgeKey<long>>(
            store.Request(),
            SqliteGraphReadPlatform.Instance);

        await source.InspectNodeAsync(1, execution, cancellationToken);
        execution.Retain(1);
        var cursor = await source.OpenEdgesAsync(1, GraphTraversalDirection.Forward, execution, cancellationToken);
        List<long> targets = [];

        // Act
        while (await cursor.ReadAsync(cancellationToken) is { } batch)
        {
            using (batch)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    targets.Add(batch[index].Neighbor);
                }
            }
        }

        ((IDisposable)cursor).Dispose();
        execution.Release(1);
        await source.DisposeAsync();

        // Assert
        Assert.Equal([2L, 3L], targets.Order());
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static GraphExecutionScope Execution(
        CancellationToken cancellationToken
    ) => new(
        new GraphQueryOptions
        {
            MaxExaminedTransitions = 100,
            MaxRetainedSearchStates = 100,
        },
        cancellationToken);

    // WHY: Releasing it closes the context and the in-memory connection, which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that work.
    private sealed class Store : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private Store(
            SqliteConnection connection,
            MappingContext context
        )
        {
            _connection = connection;
            Context = context;
        }

        private MappingContext Context { get; }

        public async ValueTask DisposeAsync()
        {
            var failure = await GraphReadCleanup.CaptureAsync(Context, null);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<Store> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var options = new DbContextOptionsBuilder<MappingContext>()
                .UseSqlite(connection, provider => provider.UseGraphs())
                .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>()
                .Options;

            var context = new MappingContext(options) { Configuration = MappingDefinitions.ConfigureBasic };
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Add(new BasicScope { Id = s_graphId });
            context.AddRange(
                new BasicNode
                {
                    StorageId = 1,
                    GraphId = s_graphId,
                    Id = 1,
                    IsActive = true,
                },
                new BasicNode
                {
                    StorageId = 2,
                    GraphId = s_graphId,
                    Id = 2,
                    IsActive = true,
                },
                new BasicNode
                {
                    StorageId = 3,
                    GraphId = s_graphId,
                    Id = 3,
                    IsActive = true,
                });

            context.AddRange(
                new BasicEdge
                {
                    StorageId = 1,
                    GraphId = s_graphId,
                    FromId = 1,
                    ToId = 2,
                },
                new BasicEdge
                {
                    StorageId = 2,
                    GraphId = s_graphId,
                    FromId = 1,
                    ToId = 3,
                });

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();

            return new Store(connection, context);
        }

        internal Task<IDbContextTransaction> BeginAsync(
            CancellationToken cancellationToken
        ) => Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        internal GraphStructuralRequest<Guid, long, SimpleEdgeKey<long>> Request()
        {
            var read = Context
                .Graph<BasicGraph>()
                .InGraph(s_graphId)
                .CaptureReadRequest();

            return new GraphStructuralRequest<Guid, long, SimpleEdgeKey<long>>(
                read.Binding,
                GraphStructuralOperation.ContainsNode,
                1,
                1,
                false,
                read.ExplicitStructural,
                read.NodePredicates,
                read.EdgePredicates,
                read.NodeDataPredicates,
                read.EdgeDataPredicates,
                read.Direction,
                read.AsOfUtc);
        }
    }
}
