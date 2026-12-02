namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks real protected index publication without saving or committing Host work.</summary>
public sealed class GraphNodeIndexLifecycleTests
{
    /// <summary>Publication borrows the actual boundary and leaves unrelated pending Host entries untouched.</summary>
    [Fact]
    public async Task RunAsync_Publication_UsesActualBoundaryAndPreservesHostTransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        fixture.Context.Add(
            new GraphNodeIndexGenerationStoreTests.Node
            {
                GraphId = 1,
                Id = 99,
            });

        var generation = Guid.NewGuid();

        // Act
        var published = await GraphNodeIndexLifecycle.RunAsync(
            fixture.Binding,
            fixture.Index,
            async (session, boundary, currentCancellationToken) =>
            {
                var store = new GraphNodeIndexGenerationStore<long>(
                    fixture.Binding.HostBinding,
                    fixture.Index,
                    GraphInstanceKey.Of(1),
                    session);

                await store.WriteGenerationAsync(generation, null, 0, new EmptyNodes(), currentCancellationToken);

                return (Published: await store.TryPublishAsync(null, generation, currentCancellationToken),
                    Bound: ReferenceEquals(boundary, session.MutationBoundary),
                    Protected: boundary.HasQualifiedRollbackMarker,
                    SameContext: ReferenceEquals(fixture.Context, session.Context));
            },
            cancellationToken);

        var hostRows = await fixture
            .Context
            .Set<GraphNodeIndexGenerationStoreTests.Node>()
            .CountAsync(cancellationToken);

        var headers = await fixture.Headers.CountAsync(cancellationToken);

        // Assert
        Assert.True(published is { Published: true, Bound: true, Protected: true, SameContext: true });
        Assert.Equal(1, headers);
        Assert.Equal(0, hostRows);
        Assert.Single(fixture.Context.ChangeTracker.Entries());
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Rolls failed publications back to the real marker and preserves the Host transaction.</summary>
    [Fact]
    public async Task RunAsync_CallbackFailure_RollsBackItsPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var failure = new InvalidOperationException("publication probe");

        // Act
        var observed = await Record.ExceptionAsync(() => GraphNodeIndexLifecycle.RunAsync<int, bool>(
            fixture.Binding,
            fixture.Index,
            async (session, _, currentCancellationToken) =>
            {
                // WHY: RunAsync awaits this callback before the fixture's outer await-using disposes its context.
                // ReSharper disable once AccessToDisposedClosure
                var store = new GraphNodeIndexGenerationStore<long>(
                    fixture.Binding.HostBinding,

                    // WHY: RunAsync awaits this callback before the fixture disposes its context.
                    // ReSharper disable once AccessToDisposedClosure
                    fixture.Index,
                    GraphInstanceKey.Of(1),
                    session);

                var generation = Guid.NewGuid();
                await store.WriteGenerationAsync(generation, null, 0, new EmptyNodes(), currentCancellationToken);
                await store.TryPublishAsync(null, generation, currentCancellationToken);

                throw failure;
            },
            cancellationToken));

        var headers = await fixture.Headers.CountAsync(cancellationToken);
        var scopes = await fixture
            .Context
            .Set<GraphNodeIndexGenerationStoreTests.Scope>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(failure, observed);
        Assert.Equal(0, headers);
        Assert.Equal(1, scopes);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>A copied descriptor cannot authorize lifecycle work on the actual provider frame.</summary>
    [Fact]
    public async Task RunAsync_ForeignDescriptor_IsRejectedBeforeCallback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var foreign = fixture.Index with { Name = "foreign" };
        var called = false;

        // Act
        var failure = await Record.ExceptionAsync(() => GraphNodeIndexLifecycle.RunAsync(
            fixture.Binding,
            foreign,
            (_, _, _) =>
            {
                called = true;

                return ValueTask.FromResult(true);
            },
            cancellationToken));

        // Assert
        Assert.IsType<GraphQueryException>(failure);
        Assert.False(called);
    }

    // WHY: Releasing it runs database I/O (ending the transaction and closing the context and connection), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private Fixture(
            SqliteConnection connection,
            GraphNodeIndexGenerationStoreTests.StorageContext context,
            IDbContextTransaction transaction,
            GraphMutationBinding<int> binding
        )
        {
            _connection = connection;
            Context = context;
            Transaction = transaction;
            Binding = binding;
            Index = binding.Descriptor.NodeIndexes.Single(index => index.Name == "spatial");
        }

        internal GraphNodeIndexGenerationStoreTests.StorageContext Context { get; }
        internal IDbContextTransaction Transaction { get; }
        internal GraphMutationBinding<int> Binding { get; }
        internal GraphNodeIndexDescriptor Index { get; }

        internal IQueryable<Dictionary<string, object>> Headers => Context
            .Set<Dictionary<string, object>>(Index.Tables!.HeaderEntityName);

        public async ValueTask DisposeAsync()
        {
            // WHY: Cleanup closes every independently owned resource without consuming a canceled forward token.
            var failure = await GraphReadCleanup.CaptureAsync(Transaction, null);
            failure = await GraphReadCleanup.CaptureAsync(Context, failure);
            failure = await GraphReadCleanup.CaptureAsync(_connection, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal static async Task<Fixture> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var context = new GraphNodeIndexGenerationStoreTests.StorageContext(
                new DbContextOptionsBuilder<GraphNodeIndexGenerationStoreTests.StorageContext>()
                    .UseSqlite(connection, provider => provider.UseGraphs())
                    .Options);

            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Add(new GraphNodeIndexGenerationStoreTests.Scope { Id = 1 });
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var host = GraphBinding.Create(context, typeof(GraphNodeIndexGenerationStoreTests.StorageGraph));
            var identity = new GraphReferenceBinding<int>(
                host.ReferenceDomain,
                1,
                host.ReferenceProvider.GetGraphReferenceComparison<int>(host.Descriptor));

            return new Fixture(
                connection,
                context,
                transaction,
                new GraphMutationBinding<int>(host, identity, null, explicitStructural: true, restricted: false));
        }
    }

    private sealed class EmptyNodes : IAsyncEnumerable<GraphNodeIndexStoredNode<long>>,
        IAsyncEnumerator<GraphNodeIndexStoredNode<long>>
    {
        private CancellationToken _cancellationToken;

        public IAsyncEnumerator<GraphNodeIndexStoredNode<long>> GetAsyncEnumerator(
            CancellationToken cancellationToken
        )
        {
            _cancellationToken = cancellationToken;

            return this;
        }

        public GraphNodeIndexStoredNode<long> Current => throw new InvalidOperationException("No node was requested.");

        public ValueTask<bool> MoveNextAsync()
        {
            _cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(false);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
