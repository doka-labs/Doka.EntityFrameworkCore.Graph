namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises real generation storage, publication and rollback using native SQLite tables.</summary>
public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Preserves old generations and typed scalar converters without saving unrelated Host entries.</summary>
    [Fact]
    public async Task WriteGenerationAsync_Publication_PreservesOldGenerationAndDoesNotSaveHostChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        fixture.Context.Add(
            new Node
            {
                GraphId = 1,
                Id = 99,
                X = 99,
                Label = "pending",
            });

        // Act
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        var initialPublished = await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, 0, 1, Rows(Point(0, 1, 9)), cancellationToken);
        var replacementPublished = await fixture.Store.TryPublishAsync(first, second, cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var oldNode = await fixture.Store.ReadNodeAsync(first, 0, cancellationToken);
        var newNode = await fixture.Store.ReadNodeAsync(second, 0, cancellationToken);
        var hostRows = await fixture
            .Context
            .Set<Node>()
            .CountAsync(cancellationToken);

        await using var command = fixture.Connection.CreateCommand();
        command.Transaction = (SqliteTransaction)fixture.Transaction.GetDbTransaction();
        command.CommandText = "SELECT K0 FROM StorageSpatial_Node WHERE Generation = $generation";
        command.Parameters.AddWithValue("$generation", first);
        var actualKeyBytes = await command.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.True(initialPublished && replacementPublished);
        Assert.Equal(second, active!.Generation);
        Assert.Equal(2, oldNode!.Coordinates.Span[0]);
        Assert.Equal(9, newNode!.Coordinates.Span[0]);
        Assert.Equal(1, newNode.Key);
        Assert.Equal("n1", actualKeyBytes);
        Assert.Equal(0, hostRows);
        Assert.Single(fixture.Context.ChangeTracker.Entries());
        Assert.True(
            Assert.IsType<TestBoundary>(fixture.Session.MutationBoundary)
                .PrivateEffectCalls
            > 0);
    }

    /// <summary>Rejects stale compare/publish claims and refuses to remove the active generation.</summary>
    [Fact]
    public async Task TryPublishAsync_StalePublicationAndActiveRetirement_CannotReplaceTheOwner()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 1)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);

        // Act
        var stale = await fixture.Store.TryPublishAsync(null, second, cancellationToken);
        var retirement = await Record.ExceptionAsync(async () =>
            await fixture.Store.RemoveGenerationAsync(first, cancellationToken));

        var active = await fixture.Store.ReadActiveAsync(cancellationToken);

        // Assert
        Assert.False(stale);
        Assert.IsType<GraphQueryException>(retirement);
        Assert.Equal(first, active!.Generation);
    }

    /// <summary>Native transaction rollback removes staged rows and header publication together.</summary>
    [Fact]
    public async Task WriteGenerationAsync_HostRollback_RemovesGenerationAndPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();

        // Act
        await fixture.Store.WriteGenerationAsync(generation, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        await fixture.Session.DisposeAsync();
        await fixture.Transaction.RollbackAsync(cancellationToken);
        await fixture.Transaction.DisposeAsync();
        var headerRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.HeaderEntityName)
            .CountAsync(cancellationToken);

        var generationRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.GenerationEntityName)
            .CountAsync(cancellationToken);

        var nodes = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.NodeEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, headerRows);
        Assert.Equal(0, generationRows);
        Assert.Equal(0, nodes);
    }

    /// <summary>Generation identity alone cannot cross the stored graph-coordinate domain.</summary>
    [Fact]
    public async Task ReadNodeAsync_ForeignGraph_CannotReadOrPublishAnotherGraphsGeneration()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(generation, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        var other = new GraphNodeIndexGenerationStore<long>(
            fixture.Binding,
            fixture.Index,
            GraphInstanceKey.Of(2),
            fixture.Session);

        // Act
        var foreignNode = await other.ReadNodeAsync(generation, 0, cancellationToken);
        var foreignGeneration = await other.ReadActiveAsync(cancellationToken);
        var publication = await Record.ExceptionAsync(async () =>
            await other.TryPublishAsync(null, generation, cancellationToken));

        // Assert
        Assert.Null(foreignNode);
        Assert.Null(foreignGeneration);
        Assert.IsType<GraphQueryException>(publication);
    }

    /// <summary>Retirement and explicit drop remove only derived index data.</summary>
    [Fact]
    public async Task RemoveGenerationAsync_RetireOldThen_DropLeavesNoPrivateGenerationHistory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, null, 0, Rows(), cancellationToken);
        await fixture.Store.TryPublishAsync(first, second, cancellationToken);

        // Act
        await fixture.Store.RemoveGenerationAsync(first, cancellationToken);
        var retired = await fixture.Store.ReadNodeAsync(first, 0, cancellationToken);
        await fixture.Store.DropAsync(cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var history = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.GenerationEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Null(retired);
        Assert.Null(active);
        Assert.Equal(0, history);
    }

    /// <summary>Orders duplicate keys in SQL with deterministic ordinals and graph scope parameters.</summary>
    [Fact]
    public async Task QueryOrdered_OrderedStorage_UsesNativeScalarsAndCompleteGenerationScope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var descriptor = fixture.Binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == "ordered");
        var store = new GraphNodeIndexGenerationStore<long>(
            fixture.Binding,
            descriptor,
            GraphInstanceKey.Of(1),
            fixture.Session);

        var generation = Guid.NewGuid();
        await store.WriteGenerationAsync(
            generation,
            0,
            3,
            Rows(Ordered(0, 1, "b"), Ordered(1, 2, "a"), Ordered(2, 3, "b")),
            cancellationToken);

        // Act
        var query = store.QueryOrdered(generation, false);
        var forward = await query
            .Select(row => EF.Property<long>(row, "K0"))
            .ToArrayAsync(cancellationToken);

        var backward = await store
            .QueryOrdered(generation, true)
            .Select(row => EF.Property<long>(row, "K0"))
            .ToArrayAsync(cancellationToken);

        var sql = query.ToQueryString();

        // Assert
        Assert.Equal(new long[] { 2, 1, 3 }, forward);
        Assert.Equal(new long[] { 3, 1, 2 }, backward);
        Assert.Contains("ORDER BY", sql, StringComparison.Ordinal);
        Assert.Contains(".param set", sql, StringComparison.Ordinal);
    }

    /// <summary>Stages a multi-batch generation without serializing it or tracking private rows.</summary>
    [Fact]
    public async Task WriteGenerationAsync_LargeInput_IsWrittenInBoundedNativeBatches()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        var points = Enumerable
            .Range(0, 97)
            .Select(index => Point(index, index + 1, index))
            .ToArray();

        // Act
        await fixture.Store.WriteGenerationAsync(generation, 0, points.Length, Rows(points), cancellationToken);
        var published = await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var final = await fixture.Store.ReadNodeAsync(generation, 96, cancellationToken);

        // Assert
        Assert.True(published);
        Assert.Equal(97, active!.Count);
        Assert.Equal(97, final!.Key);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    private static GraphNodeIndexStoredNode<long> Point(
        long ordinal,
        long key,
        double coordinate
    ) => new(
        ordinal,
        key,
        0,
        null,
        null,
        0,
        coordinate,
        [coordinate],
        [],
        key,
        key);

    private static GraphNodeIndexStoredNode<long> Ordered(
        long ordinal,
        long key,
        string value
    ) => new(
        ordinal,
        key,
        0,
        null,
        null,
        0,
        0,
        [],
        [value]);

    private static AsyncRows Rows(
        params GraphNodeIndexStoredNode<long>[] rows
    ) => new(rows);

    private sealed class AsyncRows : IAsyncEnumerable<GraphNodeIndexStoredNode<long>>
    {
        private readonly GraphNodeIndexStoredNode<long>[] _rows;

        internal AsyncRows(
            GraphNodeIndexStoredNode<long>[] rows
        )
        {
            _rows = rows;
        }

        public IAsyncEnumerator<GraphNodeIndexStoredNode<long>> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => new Cursor(_rows, cancellationToken);

        private sealed class Cursor : IAsyncEnumerator<GraphNodeIndexStoredNode<long>>
        {
            private readonly CancellationToken _cancellationToken;
            private readonly GraphNodeIndexStoredNode<long>[] _rows;
            private int _index = -1;

            internal Cursor(
                GraphNodeIndexStoredNode<long>[] rows,
                CancellationToken cancellationToken
            )
            {
                _rows = rows;
                _cancellationToken = cancellationToken;
            }

            public GraphNodeIndexStoredNode<long> Current => _rows[_index];

            public ValueTask<bool> MoveNextAsync()
            {
                _cancellationToken.ThrowIfCancellationRequested();

                return ValueTask.FromResult(++_index < _rows.Length);
            }

            // WHY: Disposal owns no resources and deliberately cannot be canceled.
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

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
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync(cancellationToken);
            var context = new StorageContext(
                new DbContextOptionsBuilder<StorageContext>()
                    .UseSqlite(connection, provider => provider.UseGraphs())
                    .Options);

            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.AddRange(new Scope { Id = 1 }, new Scope { Id = 2 });
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var binding = GraphBinding.Create(context, typeof(StorageGraph));
            var execution = new GraphExecutionScope(options, cancellationToken);
            var session = await SqliteGraphReadPlatform.Instance
                .OpenSessionAsync(binding, execution, cancellationToken);

            session.BindMutationBoundary(new TestBoundary());
            var index = binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == "spatial");

            return new Fixture(connection, context, transaction, binding, session, index);
        }
    }

    private sealed class TestBoundary : GraphRelationalMutationBoundary
    {
        internal override bool HasQualifiedRollbackMarker => true;
        internal override bool MarkerCreationAttempted => true;
        internal int PrivateEffectCalls { get; private set; }
        internal override bool EffectsMayHaveDispatched => PrivateEffectCalls > 0;
        internal override void BeforePrivateEffect() => PrivateEffectCalls++;
    }

    /// <summary>Defines one typed graph for the storage fixture.</summary>
    public sealed class StorageGraph : GraphAccess<int, long>;

    /// <summary>Maps a converted node key and a genuine migration-owned spatial index.</summary>
    public sealed class StorageContext : DbContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public StorageContext(
            DbContextOptions<StorageContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Scope>()
                .HasKey(row => row.Id);

            // WHY: Keep span-based parsing in a normal method; expression trees cannot contain ref-struct values.
            modelBuilder
                .Entity<Node>()
                .Property(row => row.Id)
                .HasConversion(
                    value => "n" + value.ToString(CultureInfo.InvariantCulture),
                    value => DecodeKey(value));

            modelBuilder.HasGraph<StorageGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Scope>(scope => scope.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node =>
                {
                    node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    node.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Axis(row => row.X)
                            .ToTables("StorageSpatial_", null));

                    node.HasOrderedIndex<string>(
                        "ordered",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Label)
                            .ToTables("StorageOrdered_", null));
                });
            });
        }

        private static long DecodeKey(
            string value
        ) => long.Parse(value.AsSpan(1), CultureInfo.InvariantCulture);
    }

    /// <summary>Retains Host identity, source coordinates, and unrelated mutable payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the converter-backed canonical node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the single spatial axis.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets unrelated Host payload.</summary>
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>Owns an explicit graph-instance source in the test model.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public int Id { get; set; }
    }
}
