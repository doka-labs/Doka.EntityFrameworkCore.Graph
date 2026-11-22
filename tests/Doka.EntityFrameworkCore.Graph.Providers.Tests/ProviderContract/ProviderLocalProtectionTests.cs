namespace Doka.Graph.Providers.Tests;

/// <summary>Checks selected native local-protection profiles using independent scoped Host transactions.</summary>
public sealed class ProviderLocalProtectionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderLocalProtectionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// PostgreSQL local writes progress in distinct scopes while the first Host transaction stays open.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_Local_ChangesPreserveIndependentGraphScopes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var first = Create(database);
        await using var second = Create(database);
        await using var observer = Create(database);
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var firstChange = await ChangeAsync(first, 1, "first", cancellationToken);

        // WHY: SQLite's qualified single-writer profile deliberately serializes writers. Only the
        // selected PostgreSQL profile promises independent local progress before the first commit.
        if (!database.Target.IsPostgres)
        {
            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var secondChange = ChangeAsync(second, 2, "second", waiterCancellation.Token);
        var blocked = false;

        if (database.Target.IsPostgres)
        {
            blocked = await ObserveAndReleaseAsync(
                observer,
                first,
                second,
                firstTransaction,
                secondChange,
                waiterCancellation,
                cancellationToken);
        }

        var secondReceipt = await secondChange;
        var stored = await second
            .Set<LocalEdge>()
            .AsNoTracking()
            .Where(row => row.GraphId == 2)
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, firstChange.Outcome);
        Assert.False(blocked);
        Assert.Equal(GraphChangeOutcome.Changed, secondReceipt.Outcome);
        Assert.Equal("second", stored);
        Assert.Empty(second.ChangeTracker.Entries());
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }

    /// <summary>PostgreSQL maintenance waits on a live local lifecycle holder in the same graph scope.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildAsync_Rebuild_RespectsTheLocalLifecycleBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var first = Create(database);
        await using var second = Create(database);
        await using var observer = Create(database);
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await ChangeAsync(first, 1, "first", cancellationToken);

        if (!database.Target.IsPostgres)
        {
            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var rebuild = Scope(second, 1)
            .Maintenance()
            .RebuildAsync(waiterCancellation.Token);

        var blocked = false;

        if (database.Target.IsPostgres)
        {
            blocked = await ObserveAndReleaseAsync(
                observer,
                first,
                second,
                firstTransaction,
                rebuild,
                waiterCancellation,
                cancellationToken);
        }

        var receipt = await rebuild;
        var report = await Scope(second, 1)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(database.Target.IsPostgres, blocked);
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.True(report.IsValid);
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }

    /// <summary>A failed rollback cancels and joins only the owned waiter, retaining every failure.</summary>
    [Fact]
    public async Task ReleaseAndJoinWaiterAsync_FailedRollback_CancelsAndJoinsTheOwnedWaiterWithoutLosingFailures()
    {
        // Arrange
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new InvalidOperationException("observer failure");
        var rollbackFailure = new InvalidOperationException("rollback failure");
        var callbackFailure = new InvalidOperationException("cancellation callback failure");
        var operationFailure = new OperationCanceledException("waiter cancellation", waiterCancellation.Token);
        await using var completionRegistration =
            waiterCancellation.Token.Register(() => waiter.TrySetException(operationFailure));

        await using var failingRegistration = waiterCancellation.Token.Register(() => throw callbackFailure);

        // Act
        var failure = await ReleaseAndJoinWaiterAsync(
            () => Task.FromException(rollbackFailure),
            waiterCancellation,
            waiter.Task,
            primary);

        // Assert
        Assert.True(waiterCancellation.IsCancellationRequested);
        Assert.True(waiter.Task.IsCompleted);
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Equal(4, failures.Count);
        Assert.Contains(failures, candidateFailure => ReferenceEquals(primary, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(rollbackFailure, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(callbackFailure, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(operationFailure, candidateFailure));
    }

    /// <summary>Ordinary blocker release joins its operation without canceling its owned waiter.</summary>
    [Fact]
    public async Task ReleaseAndJoinWaiterAsync_SuccessfulRollback_DoesNotCancelTheOwnedWaiter()
    {
        // Arrange
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var rollbackCalled = false;

        // Act
        var failure = await ReleaseAndJoinWaiterAsync(
            () =>
            {
                rollbackCalled = true;

                return Task.CompletedTask;
            },
            waiterCancellation,
            Task.CompletedTask,
            null);

        // Assert
        Assert.True(rollbackCalled);
        Assert.False(waiterCancellation.IsCancellationRequested);
        Assert.Null(failure);
    }

    private static LocalContext Create(
        ProviderDatabase database
    ) => database.CreateContext<LocalContext>(options => new LocalContext(options));

    private static GraphScope<long, long, long> Scope(
        LocalContext host,
        long graph
    ) => host
        .Graph<LocalGraph>()
        .InGraph(graph);

    private static Task<GraphChangeReceipt> ChangeAsync(
        LocalContext host,
        long graph,
        string value,
        CancellationToken cancellationToken
    ) => Scope(host, graph)
        .Mutations()
        .Edge(graph)
        .WithData(LocalGraph.Data)
        .ReplaceAsync(new LocalData(value), cancellationToken);

    private static async Task SeedAsync(
        ProviderDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = Create(database);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(new LocalInstance { Id = 1 }, new LocalInstance { Id = 2 });
        host.AddRange(
            new LocalNode
            {
                GraphId = 1,
                Id = 11,
            },
            new LocalNode
            {
                GraphId = 1,
                Id = 12,
            },
            new LocalNode
            {
                GraphId = 2,
                Id = 21,
            },
            new LocalNode
            {
                GraphId = 2,
                Id = 22,
            });

        host.AddRange(
            new LocalEdge
            {
                GraphId = 1,
                Id = 1,
                Source = 11,
                Target = 12,
                Label = "one",
            },
            new LocalEdge
            {
                GraphId = 2,
                Id = 2,
                Source = 21,
                Target = 22,
                Label = "two",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        // WHY: The actual Host coordinator publishes new instances and their initial population.
        // Explicit rebuild then establishes the maintenance baseline before concurrent ordinary work.
        await Scope(host, 1)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await Scope(host, 2)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<bool> ObserveUntilCompleteAsync(
        LocalContext observer,
        LocalContext blocker,
        LocalContext waiter,
        Task operation,
        CancellationToken cancellationToken
    )
    {
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var blockerId = ((NpgsqlConnection)blocker.Database.GetDbConnection()).ProcessID;
        var waiterId = ((NpgsqlConnection)waiter.Database.GetDbConnection()).ProcessID;
        await using var command = observer
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT @blocker = ANY(pg_blocking_pids(@waiter))";
        command.Parameters.Add(new NpgsqlParameter("blocker", blockerId));
        command.Parameters.Add(new NpgsqlParameter("waiter", waiterId));

        while (!operation.IsCompleted)
        {
            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return true;
            }

            // WHY: This yields the observer connection between native lock observations. The
            // verdict comes from PostgreSQL's blocker relation, never an elapsed-time threshold.
            await Task.WhenAny(operation, Task.Delay(10, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
        }

        return false;
    }

    private static async Task<bool> ObserveAndReleaseAsync(
        LocalContext observer,
        LocalContext blocker,
        LocalContext waiter,
        IDbContextTransaction transaction,
        Task operation,
        CancellationTokenSource waiterCancellation,
        CancellationToken cancellationToken
    )
    {
        Exception? failure = null;
        var observed = false;

        try
        {
            observed = await ObserveUntilCompleteAsync(observer, blocker, waiter, operation, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await ReleaseAndJoinWaiterAsync(
            () => transaction.RollbackAsync(CancellationToken.None),
            waiterCancellation,
            operation,
            failure);

        GraphReadCleanup.Throw(failure);

        return observed;
    }

    private static async Task<Exception?> ReleaseAndJoinWaiterAsync(
        Func<Task> rollback,
        CancellationTokenSource waiterCancellation,
        Task operation,
        Exception? failure
    )
    {
        try
        {
            // WHY: This callback releases the blocker during cleanup; operation cancellation cannot abandon it.
            await rollback();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);

            try
            {
                // WHY: Failed rollback can retain the blocker lock until the outer fixture unwinds.
                // Cancel this helper's owned waiter before joining it so cleanup can reach that unwind.
                await waiterCancellation.CancelAsync();
            }
            catch (Exception cancellationFailure)
            {
                failure = GraphReadCleanup.Combine(failure, cancellationFailure);
            }
        }

        try
        {
            await operation;
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        return failure;
    }

    private sealed class LocalContext : DbContext
    {
        public LocalContext(
            DbContextOptions<LocalContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<LocalInstance>()
                .ToTable("LocalInstances")
                .HasKey(row => row.Id);

            model
                .Entity<LocalInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalNode>()
                .ToTable("LocalNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<LocalNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalEdge>()
                .ToTable("LocalEdges")
                .HasKey(row => row.Id);

            model
                .Entity<LocalEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<LocalEdge>()
                .Property(row => row.Label)
                .HasMaxLength(120);

            model.HasGraph<LocalGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.local-protection")
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<LocalInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<LocalNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<LocalEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(LocalGraph.Data, data => data.Map(value => value.Label, row => row.Label)));

                graph.Adjacency(storage => storage
                    .ToTables("LocalAdjacency")
                    .CompactNodeReferences());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LocalData> Data { get; } = new("providers.local-data");
    }

    private sealed record LocalData(string Label);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalEdge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = string.Empty;
    }
}
