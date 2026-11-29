namespace Doka.Graph.Providers.Tests;

/// <summary>Checks that ordinary Host persistence visits affected owners rather than unrelated graph rows.</summary>
public sealed class ProviderHostIncrementalTests
{
    private static readonly string[] s_expectedProviderHostIncremental1 = ["node", "node"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostIncrementalTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses every native primary portable profile and each kind of local Host transition.</summary>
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

                if (target is { IsSqlite: false, IsPostgres: false })
                {
                    continue;
                }

                foreach (var operation in new[]
                    {
                        "edge-add",
                        "edge-update",
                        "edge-delete",
                        "node-data",
                        "node-add",
                        "isolated-node-delete",
                    })
                {
                    cases.Add(target.Alias, operation);
                }
            }

            return cases;
        }
    }

    /// <summary>The same local transition executes the same native command work at different graph sizes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task SaveGraphHostChangesAsync_LocalHost_SaveNativeCommandCountDoesNotGrowWithUnrelatedPopulation(
        string target,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var small = await ArrangeAsync(target, operation, 8, cancellationToken);
        await using var large = await ArrangeAsync(target, operation, 40, cancellationToken);
        var smallBefore = small.Probe.Capture();
        var largeBefore = large.Probe.Capture();

        // Act
        var smallSaved = await small.Host.SaveGraphHostChangesAsync(small.Host.SaveChangesAsync, cancellationToken);
        var smallWork = small
            .Probe
            .Capture()
            .Since(smallBefore);

        var largeSaved = await large.Host.SaveGraphHostChangesAsync(large.Host.SaveChangesAsync, cancellationToken);
        var largeWork = large
            .Probe
            .Capture()
            .Since(largeBefore);

        var smallReport = await Scope(small.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var largeReport = await Scope(large.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, smallSaved);
        Assert.Equal(1, largeSaved);
        Assert.True(smallWork.Starts > 0);

        // WHY: Native command counts are deterministic algorithmic work, independent of CPU
        // speed, machine contention or database latency. No elapsed/memory threshold is asserted.
        Assert.Equal(smallWork.Starts, largeWork.Starts);
        Assert.True(smallReport.IsValid);
        Assert.True(largeReport.IsValid);
        Assert.Same(small.Transaction, small.Host.Database.CurrentTransaction);
        Assert.Same(large.Transaction, large.Host.Database.CurrentTransaction);
    }

    /// <summary>Unrelated corruption remains diagnosable without hidden repair or a full audit.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_LocalIsolatedNodeDeletion_DoesNotRepairUnrelatedMissingArc(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "isolated-node-delete", 8, cancellationToken);
        var removed = await state.Host.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"IncrementalAdjacencyMultiArc\"",
            cancellationToken);

        // Act
        var saved = await state.Host.SaveGraphHostChangesAsync(state.Host.SaveChangesAsync, cancellationToken);
        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var isolatedPresent = await state
            .Host
            .Set<Node>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == 8, cancellationToken);

        // Assert
        Assert.Equal(1, removed);
        Assert.Equal(1, saved);
        Assert.False(isolatedPresent);
        Assert.False(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }

    /// <summary>A corrupt affected original is rejected before the Host receives persistence control.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_LocalOriginal_ChangeRejectsItsMissingBeforeArcBeforeHostCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "edge-update", 8, cancellationToken);
        var removed = await state.Host.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"IncrementalAdjacencyMultiArc\"",
            cancellationToken);

        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => state.Host.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                callbacks++;

                // WHY: SaveGraphHostChangesAsync awaits this save callback before the captured Host scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                return await state.Host.SaveChangesAsync(callbackCancellationToken);
            },
            cancellationToken));

        state.Host.ChangeTracker.Clear();
        var stored = await state
            .Host
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, removed);
        Assert.Equal(0, callbacks);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("edge", stored.Label);
        Assert.False(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }

    /// <summary>Different existing owners keep their original images across successive saves in one group.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_MultipleHost_SavesRestoreDistinctExistingRowsAfterLaterGroupFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "node-data", 8, cancellationToken);
        var marker = new InvalidOperationException("Failure after the second distinct Host owner was saved.");
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(state.Host)
            .Mutations()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await state.Host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            return await state.Host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    var second = await state
                        .Host
                        .Set<Node>()
                        .SingleAsync(row => row.Id == 2, callbackCancellationToken);

                    second.Label = "second-owner";

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await state.Host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            return await state.Host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);

                    throw marker;
                },
                cancellationToken));

        state.Host.ChangeTracker.Clear();
        var labels = await state
            .Host
            .Set<Node>()
            .AsNoTracking()
            .Where(row => row.Id <= 2)
            .OrderBy(row => row.Id)
            .Select(row => row.Label)
            .ToListAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Same(marker, failure);
        Assert.Equal(2, callbacks);
        Assert.Equal(s_expectedProviderHostIncremental1, labels);
        Assert.True(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }

    private async Task<Case> ArrangeAsync(
        string target,
        string operation,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        ProviderNativeCommandProbe? probe = null;
        IncrementalContext? host = null;

        try
        {
            probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
            host = database.CreateContext<IncrementalContext>(
                options => new IncrementalContext(options),
                sharedConnection: probe.Connection);

            await host.Database.EnsureCreatedAsync(cancellationToken);
            var transaction =
                await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

            for (var index = 1; index <= nodes; index++)
            {
                host.Add(new Node { Id = index });
            }

            host.Add(
                new Edge
                {
                    Id = 11,
                    Source = 1,
                    Target = 2,
                });

            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            host.ChangeTracker.Clear();

            switch (operation)
            {
                case "edge-add":
                    host.Add(
                        new Edge
                        {
                            Id = 12,
                            Source = 2,
                            Target = 3,
                        });

                    break;
                case "edge-update":
                    (await host
                        .Set<Edge>()
                        .SingleAsync(cancellationToken)).Label = "changed";

                    break;
                case "edge-delete":
                    host.Remove(
                        await host
                            .Set<Edge>()
                            .SingleAsync(cancellationToken));

                    break;
                case "node-data":
                    (await host
                        .Set<Node>()
                        .SingleAsync(row => row.Id == 1, cancellationToken)).Label = "changed";

                    break;
                case "node-add":
                    host.Add(new Node { Id = nodes + 1 });

                    break;
                case "isolated-node-delete":
                    host.Remove(
                        await host
                            .Set<Node>()
                            .SingleAsync(row => row.Id == nodes, cancellationToken));

                    break;
                default:
                    throw new InvalidOperationException("The local transition fixture does not recognize this case.");
            }

            return new Case(database, probe, host, transaction);
        }
        catch
        {
            if (host is not null)
            {
                await host.DisposeAsync();
            }

            if (probe is not null)
            {
                await probe.DisposeAsync();
            }

            await database.DisposeAsync();

            throw;
        }
    }

    private static GraphScope<long, long, long> Scope(
        IncrementalContext host
    ) => host
        .Graph<IncrementalGraph>()
        .InGraph(1L);

    private sealed class IncrementalContext : DbContext
    {
        public IncrementalContext(
            DbContextOptions<IncrementalContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<Node>()
                .ToTable("IncrementalNodes")
                .HasKey(row => row.Id);

            model
                .Entity<Node>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Node>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model
                .Entity<Edge>()
                .ToTable("IncrementalEdges")
                .HasKey(row => row.Id);

            model
                .Entity<Edge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Edge>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model.HasGraph<IncrementalGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.incremental-host")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<Node>(node => node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled)
                    .HasData(IncrementalGraph.NodeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Edges<Edge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(IncrementalGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Adjacency(storage => storage.ToTables("IncrementalAdjacency"));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IncrementalGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("incremental.node");
        internal static GraphData<LabelValue> EdgeData { get; } = new("incremental.edge");
    }

    private sealed record LabelValue(string Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long Id { get; set; }
        public string Label { get; set; } = "node";
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = "edge";
    }

    private sealed record Case(
        ProviderDatabase Database,
        ProviderNativeCommandProbe Probe,
        IncrementalContext Host,
        IDbContextTransaction Transaction
    ) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Host.DisposeAsync();
            await Probe.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
