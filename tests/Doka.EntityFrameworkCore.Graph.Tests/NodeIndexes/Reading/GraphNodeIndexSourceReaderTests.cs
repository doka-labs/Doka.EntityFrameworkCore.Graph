namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies detached index projection against an actual SQLite provider.</summary>
public sealed class GraphNodeIndexSourceReaderTests
{
    /// <summary>Projects ordered model components without converting their concrete numeric type.</summary>
    [Fact]
    public async Task ToArrayAsync_OrderedProjection_PreservesModelComponentTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(Node.Create(1, 7, true, true, true));
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var source = Source(context);
        var selection = new GraphNodeIndexSourceDescriptor(
            source.Path,
            (Expression<Func<Node, bool>>)(row => row.Active),
            Array.Empty<LambdaExpression>(),
            source.Key,
            Array.Empty<GraphPropertyDescriptor>());

        // Act
        var rows = await GraphNodeIndexSourceReader
            .Project<long>(context, source, selection, GraphInstanceKey.Of(1), 0, null)
            .ToArrayAsync(cancellationToken);

        // Assert
        var row = Assert.Single(rows);
        Assert.Equal(7L, row.Key);
        Assert.Equal(7L, Assert.IsType<long>(Assert.Single(row.SortValues)));
        Assert.Empty(row.Coordinates);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Projects an explicitly mapped shadow coordinate from SQL rather than tracked Host state.</summary>
    [Fact]
    public async Task Project_Shadow_CoordinateComesFromItsMappedSqlColumn()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var node = Node.Create(1, 1, true, true, true);
        context.Add(node);
        context
            .Entry(node)
            .Property<double>("ShadowAxis")
            .CurrentValue = 9.75;

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var source = Source(context);
        var selection = new GraphNodeIndexSourceDescriptor(
            source.Path,
            (Expression<Func<Node, bool>>)(row => row.Active),
            new LambdaExpression[] { (Expression<Func<Node, double>>)(row => EF.Property<double>(row, "ShadowAxis")) },
            null,
            Array.Empty<GraphPropertyDescriptor>());

        // Act
        var query = GraphNodeIndexSourceReader.Project<long>(
            context,
            source,
            selection,
            GraphInstanceKey.Of(1),
            0,
            null);

        var rows = await query.ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(
            9.75,
            Assert.Single(
                Assert.Single(rows)
                    .Coordinates));

        Assert.Contains("ShadowAxis", query.ToQueryString(), StringComparison.Ordinal);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Releases iterator reservations when cancellation interrupts a suspended native population.</summary>
    [Fact]
    public async Task MoveNextAsync_CancellationBetweenRows_ReleasesReservationsWithoutOwningTheSession()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(Node.Create(1, 1, true, true, true), Node.Create(1, 2, true, true, true));
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 8,
                MaxExaminedTransitions = 10,
            },
            null,
            observations,
            forward.Token);

        var binding = GraphBinding.Create(context, typeof(PopulationGraph));
        var source = Source(context);
        var selection = Selection(source, row => row.Active);
        var index = new GraphNodeIndexDescriptor(
            "position",
            GraphNodeIndexKind.Kd,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Fixed,
            2,
            null,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            new[] { selection },
            null);

        var platform = SqliteGraphReadPlatform.Instance;
        await using var session = await platform.OpenSessionAsync(binding, execution, cancellationToken);
        await using var cursor = GraphNodeIndexSourceReader
            .ReadAsync<long>(binding, GraphInstanceKey.Of(1), index, platform, session, forward.Token)
            .GetAsyncEnumerator(forward.Token);

        // Act
        var first = await cursor.MoveNextAsync();

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        forward.Cancel();
        var failure = await Record.ExceptionAsync(async () => await cursor.MoveNextAsync());
        var rowsStillReadable = await context
            .Set<Node>()
            .CountAsync(cancellationToken);

        var ledger = observations.Capture();

        // Assert
        Assert.True(first);
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, execution.ExaminedTransitions);
        Assert.Equal(2, rowsStillReadable);
        Assert.Same(context, session.Context);
        Assert.Equal(GraphObservationInvalidity.None, ledger.Invalidity);
        Assert.Equal(0, ledger.ObservedRetained);
        Assert.Equal(
            0,
            ledger.Role(GraphRetainedRole.ProjectionRow)
                .Current);

        Assert.Equal(
            0,
            ledger.Role(GraphRetainedRole.SourceCursor)
                .Current);

        Assert.Equal(ledger.Acquired, ledger.Released);
    }

    /// <summary>Combines graph scope, Host filter, source membership and index membership in SQL.</summary>
    [Fact]
    public async Task Project_Projection_PreservesEveryPopulationPredicateWithoutLoadingHostRows()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(
            Node.Create(1, 1, true, true, true),
            Node.Create(1, 2, false, true, true),
            Node.Create(1, 3, true, false, true),
            Node.Create(2, 4, true, true, true),
            Node.Create(1, 5, true, true, false));

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var source = Source(context);
        var selection = Selection(source, row => row.Active);

        // Act
        var query = GraphNodeIndexSourceReader.Project<long>(
            context,
            source,
            selection,
            GraphInstanceKey.Of(1),
            0,
            null);

        var sql = query.ToQueryString();
        var rows = await query.ToArrayAsync(cancellationToken);

        // Assert
        var row = Assert.Single(rows);
        Assert.Equal(1, row.Key);
        Assert.Equal(0, row.SourceOrdinal);
        Assert.Equal(new[] { 1.25, -1.5 }, row.Coordinates);
        Assert.Empty(row.SortValues);
        Assert.DoesNotContain(nameof(Node.Payload), sql, StringComparison.Ordinal);
        Assert.Contains(nameof(Node.Allowed), sql, StringComparison.Ordinal);
        Assert.Contains(nameof(Node.Active), sql, StringComparison.Ordinal);
        Assert.Contains(nameof(Node.Visible), sql, StringComparison.Ordinal);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>An untranslatable membership callback fails instead of filtering materialized entities.</summary>
    [Fact]
    public async Task Project_MembershipCallback_CannotFallBackToClientFiltering()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var source = Source(context);
        var selection = Selection(source, row => ClientOnly(row.Id));

        // Act
        var query = GraphNodeIndexSourceReader.Project<long>(
            context,
            source,
            selection,
            GraphInstanceKey.Of(1),
            0,
            null);

        var failure = await Record.ExceptionAsync(() => query.ToArrayAsync(cancellationToken));

        // Assert
        var translation = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("translated", translation.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rejects a request using the wrong canonical node-key type before any source execution.</summary>
    [Fact]
    public void Project_Projection_RejectsWrongCanonicalKeyType()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var source = Source(context);
        var selection = Selection(source, row => row.Active);

        // Act
        var failure = Record.Exception(() =>

            // WHY: Record.Exception invokes this validation callback synchronously before context disposal.
            // ReSharper disable once AccessToDisposedClosure
            GraphNodeIndexSourceReader.Project<Guid>(context, source, selection, GraphInstanceKey.Of(1), 0, null));

        // Assert
        var graph = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, graph.Reason);
    }

    private static bool ClientOnly(
        long value
    ) => value > 0;

    private static GraphSourceDescriptor Source(
        PopulationContext context
    ) => GraphModelMapping
        .Get(context.Model, typeof(PopulationGraph))
        .Sources
        .Single(source => source.Kind is GraphSourceKind.Node);

    private static GraphNodeIndexSourceDescriptor Selection(
        GraphSourceDescriptor source,
        Expression<Func<Node, bool>> predicate
    ) => new(
        source.Path,
        predicate,
        new LambdaExpression[]
        {
            (Expression<Func<Node, double>>)(row => row.X), (Expression<Func<Node, double>>)(row => row.Y),
        },
        null,
        Array.Empty<GraphPropertyDescriptor>());

    private static PopulationContext Create(
        SqliteConnection connection
    ) => new(
        new DbContextOptionsBuilder<PopulationContext>()
            .UseSqlite(connection, provider => provider.UseGraphs())
            .Options);

    /// <summary>Defines the existing node identity used by this isolated SQL projection fixture.</summary>
    public sealed class PopulationGraph : GraphAccess<int, long>;

    /// <summary>Maps a small Host population and an ordinary source-membership predicate.</summary>
    public sealed class PopulationContext : DbContext
    {
        /// <summary>Uses the test-owned SQLite connection.</summary>
        public PopulationContext(
            DbContextOptions<PopulationContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<PopulationScope>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<PopulationScope>()
                .HasData(
                    new PopulationScope { Id = 1 },
                    new PopulationScope { Id = 2 });

            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property<double>("ShadowAxis");

            modelBuilder
                .Entity<Node>()
                .HasQueryFilter(row => row.Visible);

            modelBuilder.HasGraph<PopulationGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<PopulationScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Allowed));
            });
        }
    }

    /// <summary>Provides the mapped instance population required by the ordinary Graph contract.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PopulationScope
    {
        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Contains both index scalars and a payload that must never be selected by the reader.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph address.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the canonical node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first coordinate.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the second coordinate.</summary>
        public double Y { get; set; }

        /// <summary>Gets or sets ordinary graph source membership.</summary>
        public bool Allowed { get; set; }

        /// <summary>Gets or sets index membership.</summary>
        public bool Active { get; set; }

        /// <summary>Gets or sets the Host global query-filter input.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets unrelated Host payload.</summary>
        public string Payload { get; set; } = "unselected Host payload";

        /// <summary>Creates deterministic source variants for the native membership test.</summary>
        public static Node Create(
            int graph,
            long id,
            bool allowed,
            bool active,
            bool visible
        ) => new()
        {
            GraphId = graph,
            Id = id,
            X = id + 0.25,
            Y = -id - 0.5,
            Allowed = allowed,
            Active = active,
            Visible = visible,
        };
    }
}
