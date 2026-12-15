namespace Doka.Graph.Providers.Tests;

/// <summary>Checks broad native Host transitions without repeating their already protected before validation.</summary>
public sealed class ProviderPreparedSuspensionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPreparedSuspensionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses actual SQLite and PostgreSQL profiles with the same identifiable unfiltered source page.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                if (target.IsSqlite
                    || target.IsPostgres)
                {
                    cases.Add(target.Alias, "success");
                    cases.Add(target.Alias, "invalid-before");
                    cases.Add(target.Alias, "callback-failure");
                }
            }

            return cases;
        }
    }

    /// <summary>First coverage reserves rollback state before a coordinated instance and child insertion.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task
        SaveGraphHostChangesAsync_FirstCoordinatedInstanceNodesAndOriginal_PublishCoverageWithoutLateBootstrap(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PreparedContext>(options => new PreparedContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Add(
            new Instance
            {
                Id = 1,
                Revision = 1,
            });

        host.AddRange(new Node { Id = 1 }, new Node { Id = 2 });
        host.Add(
            new Edge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            });

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var report = await Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var path = await Scope(host)
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(4, saved);
        Assert.True(report.IsValid);
        Assert.Equal(
            11L,
            Assert.Single(path.Path!)
                .Edge.Key);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Validates before state once, rejects corruption before callbacks, and preserves rollback.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task SaveGraphHostChangesAsync_BroadHost_SaveConsumesOnePreparedBeforeDefinitionAndKeepsNativeGuards(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var probe = new SourceScanProbe();
        await using var host = CreateProbedHost(database, probe);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Add(
            new Instance
            {
                Id = 1,
                Revision = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        AddEdgeAndIsolatedNode(host);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var instance = await host
            .Set<Instance>()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        // WHY: A written instance participation input affects the whole definition. Deleting
        // an isolated node is only a local incident transition and must not require this audit.
        instance.Revision = 2;

        if (scenario == "invalid-before")
        {
            var removed = await host.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"PreparedAdjacencyMultiArc\"",
                cancellationToken);

            if (removed != 1)
            {
                throw new InvalidOperationException("The seeded corruption must withdraw its one native arc.");
            }
        }

        var marker = new InvalidOperationException("The Host callback failed after its actual native save.");
        var callbacks = 0;
        var beforeScans = 0;
        var saved = 0;
        probe.Enabled = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            saved = await host.SaveGraphHostChangesAsync(
                async callbackCancellationToken =>
                {
                    callbacks++;
                    beforeScans = probe.FullNodePages;
                    probe.Enabled = false;
                    var count = await host.SaveChangesAsync(callbackCancellationToken);

                    if (scenario == "callback-failure")
                    {
                        throw marker;
                    }

                    return count;
                },
                cancellationToken);
        });

        if (callbacks == 0)
        {
            beforeScans = probe.FullNodePages;
        }

        probe.Enabled = false;
        host.ChangeTracker.Clear();
        var isolatedPresent = await host
            .Set<Node>()
            .AsNoTracking()
            .AnyAsync(node => node.Id == 3, cancellationToken);

        var revision = await host
            .Set<Instance>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var report = await Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var reachable = scenario != "invalid-before"
            && await Scope(host)
                .CanReachAsync(1, 2, cancellationToken);

        // Assert
        Assert.Equal(1, beforeScans);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.True(isolatedPresent);
        Assert.Equal(
            scenario == "success"
                ? 2
                : 1,
            revision);

        AssertScenarioOutcome(
            scenario,
            callbacks,
            failure,
            marker,
            saved,
            report.IsValid,
            reachable);
    }

    private static PreparedContext CreateProbedHost(
        ProviderDatabase database,
        SourceScanProbe probe
    ) => database.CreateContext<PreparedContext>(options => new PreparedContext(
        new DbContextOptionsBuilder<PreparedContext>(options).AddInterceptors(probe)
            .Options));

    /// <summary>Adds the edge 1 to 2 and the isolated node 3 to the already saved instance.</summary>
    private static void AddEdgeAndIsolatedNode(
        PreparedContext host
    )
    {
        host.AddRange(new Node { Id = 1 }, new Node { Id = 2 }, new Node { Id = 3 });
        host.Add(
            new Edge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            });
    }

    private static void AssertScenarioOutcome(
        string scenario,
        int callbacks,
        Exception? failure,
        InvalidOperationException marker,
        int saved,
        bool valid,
        bool reachable
    )
    {
        if (scenario == "invalid-before")
        {
            Assert.Equal(0, callbacks);
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.False(valid);
        }
        else if (scenario == "callback-failure")
        {
            Assert.Equal(1, callbacks);
            Assert.Same(marker, failure);
            Assert.True(valid);
            Assert.True(reachable);
        }
        else
        {
            Assert.Equal(1, callbacks);
            Assert.Null(failure);
            Assert.Equal(1, saved);
            Assert.True(valid);
            Assert.True(reachable);
        }
    }

    private static GraphScope<long, long, long> Scope(
        PreparedContext host
    ) => host
        .Graph<PreparedGraph>()
        .InGraph(1L);

    private sealed class PreparedContext : DbContext
    {
        public PreparedContext(
            DbContextOptions<PreparedContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<Node>()
                .ToTable("PreparedNodes")
                .HasKey(node => node.Id);

            model
                .Entity<Node>()
                .Property(node => node.Id)
                .ValueGeneratedNever();

            model
                .Entity<Instance>()
                .ToTable("PreparedInstances")
                .HasKey(row => row.Id);

            model
                .Entity<Instance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Edge>()
                .ToTable("PreparedEdges")
                .HasKey(edge => edge.Id);

            model
                .Entity<Edge>()
                .Property(edge => edge.Id)
                .ValueGeneratedNever();

            model.HasGraph<PreparedGraph>(graph =>
            {
                graph
                    .HasIdentity("prepared.suspension")
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<Instance>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .WhereSource(row => row.Revision > 0));

                graph.Nodes<Node>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<Edge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage => storage.ToTables("PreparedAdjacency"));
            });
        }
    }

    private sealed class SourceScanProbe : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal int FullNodePages { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData data,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            // WHY: This scoped fixture fits one native page. The full source query includes
            // only the graph domain; addressed physical/logical images also compare the node Id.
            if (Enabled
                && command.CommandText.Contains("FROM \"PreparedNodes\"", StringComparison.Ordinal)
                && !command.CommandText.Contains("\"Id\" =", StringComparison.Ordinal))
            {
                FullNodePages++;
            }

            return ValueTask.FromResult(result);
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PreparedGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long GraphId { get; set; } = 1;
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Instance
    {
        public long Id { get; set; }
        public int Revision { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long GraphId { get; set; } = 1;
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
