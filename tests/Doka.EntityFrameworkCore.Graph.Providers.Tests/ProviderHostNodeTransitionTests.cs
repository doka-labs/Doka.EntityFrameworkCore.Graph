namespace Doka.Graph.Providers.Tests;

/// <summary>Checks compact principal movement, incident attribution and rollback through public Host saves.</summary>
public sealed class ProviderHostNodeTransitionTests
{
    private static readonly string[] s_expectedProviderHostNodeTransition1 =
        ["first-owner", "second-owner", "edge"];

    private static readonly string[] s_expectedProviderHostNodeTransition2 = ["edge", "edge", "edge"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostNodeTransitionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs primary portable profiles with successful, failing and jointly tracked transitions.</summary>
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

                cases.Add(target.Alias, "success");
                cases.Add(target.Alias, "callback-failure");
                cases.Add(target.Alias, "joint-edge");
            }

            return cases;
        }
    }

    /// <summary>A mutable Host alias can move a canonical compact key without becoming an EF Added entry.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task
        SaveGraphHostChangesAsync_CanonicalNodeMovement_UpdatesRetainedCompactGenerationsAndPreservesRollback(
            string target,
            string scenario
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, 3, cancellationToken);
        await using var transaction = await state.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await Scope(state.Host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var node = await state
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken);

        node.CanonicalId = 2001;

        if (scenario == "joint-edge")
        {
            (await state
                .Host
                .Set<Edge>()
                .SingleAsync(row => row.Id == 11, cancellationToken)).Label = "first-owner";

            (await state
                .Host
                .Set<Edge>()
                .SingleAsync(row => row.Id == 12, cancellationToken)).Label = "second-owner";
        }

        var marker = new InvalidOperationException("Failure after canonical node movement was persisted.");
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => state.Host.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                callbacks++;

                // WHY: SaveGraphHostChangesAsync awaits this save callback before the captured Host scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                var saved = await state.Host.SaveChangesAsync(callbackCancellationToken);

                if (scenario == "callback-failure")
                {
                    throw marker;
                }

                return saved;
            },
            cancellationToken));

        state.Host.ChangeTracker.Clear();
        var oldPresent = await Scope(state.Host)
            .ContainsNodeAsync(1001L, cancellationToken);

        var newPresent = await Scope(state.Host)
            .ContainsNodeAsync(2001L, cancellationToken);

        var source = scenario == "callback-failure"
            ? 1001L
            : 2001L;

        var neighbors = await Scope(state.Host)
            .OutgoingNeighborsOf(source)
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        var labels = await state
            .Host
            .Set<Edge>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Label)
            .ToListAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callbacks);
        Assert.Equal(scenario == "callback-failure", oldPresent);
        Assert.Equal(scenario != "callback-failure", newPresent);
        Assert.Equal(new long[] { 1002, 1003, 1004 }, neighbors.Order());
        Assert.Equal(
            scenario == "joint-edge"
                ? s_expectedProviderHostNodeTransition1
                : s_expectedProviderHostNodeTransition2,
            labels);

        Assert.True(report.IsValid);
        Assert.Same(transaction, state.Host.Database.CurrentTransaction);

        if (scenario == "callback-failure")
        {
            Assert.Same(marker, failure);
        }
        else
        {
            Assert.Null(failure);
        }
    }

    /// <summary>Native incident identity work grows with node degree rather than all pairs of incident rows.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_CanonicalNodeIncident_WorkHasNoQuadraticIdentityComparisonRoundtrips(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var small = await ArrangeAsync(target, 12, cancellationToken);
        await using var large = await ArrangeAsync(target, 96, cancellationToken);
        await using var smallTransaction = await small.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await using var largeTransaction = await large.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        (await small
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken)).CanonicalId = 2001;

        (await large
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken)).CanonicalId = 2001;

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

        var smallCount = await Scope(small.Host)
            .OutgoingNeighborsOf(2001L)
            .LongCountAsync(cancellationToken);

        var largeCount = await Scope(large.Host)
            .OutgoingNeighborsOf(2001L)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, smallSaved);
        Assert.Equal(1, largeSaved);
        Assert.Equal(12L, smallCount);
        Assert.Equal(96L, largeCount);
        Assert.True(smallWork.Starts > 0);

        // WHY: Eight times the affected degree permits linear row maintenance and bounded
        // page/metadata overhead. This detects quadratic DB roundtrips without timing a CPU.
        Assert.True(largeWork.Starts <= smallWork.Starts * 10);
        Assert.Same(smallTransaction, small.Host.Database.CurrentTransaction);
        Assert.Same(largeTransaction, large.Host.Database.CurrentTransaction);
    }

    /// <summary>Capturing generations receive the same canonical-node transition as the active generation.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CanonicalNode_MoveDuringOnlineCapturePublishesBothCompactGenerations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, 3, cancellationToken);
        var moved = false;

        // Act
        var receipt = await Scope(state.Host)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await using (var host = Context(state.Database))
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var host = Context(state.Database);
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        (await host
                            .Set<Writer>()
                            .SingleAsync(row => row.StorageId == 1, callbackCancellationToken)).CanonicalId = 2001;

                        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                        moved = true;
                    }
                },
                cancellationToken);

        // WHY: Maintenance validation uses the protected maintenance boundary even though
        // it does not alter authoritative data; ordinary query isolation is weaker on PostgreSQL.
        await using var inspection = await state.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var oldPresent = await Scope(state.Host)
            .ContainsNodeAsync(1001L, cancellationToken);

        var neighbors = await Scope(state.Host)
            .OutgoingNeighborsOf(2001L)
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(moved);
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.True(report.IsValid);
        Assert.False(oldPresent);
        Assert.Equal(new long[] { 1002, 1003, 1004 }, neighbors.Order());
    }

    private async Task<State> ArrangeAsync(
        string target,
        int degree,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        ProviderNativeCommandProbe? probe = null;
        MoveContext? host = null;

        try
        {
            probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
            host = database.CreateContext<MoveContext>(
                options => new MoveContext(options),
                sharedConnection: probe.Connection);

            await host.Database.EnsureCreatedAsync(cancellationToken);

            // WHY: This arrangement represents existing Host data behind a separate mutable
            // table-sharing alias. The functional Act always uses coordinated public Host saves.
            for (var index = 1; index <= degree + 1; index++)
            {
                await host.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "MoveNodes" ("StorageId", "CanonicalId", "Enabled", "Label")
                    VALUES ({0}, {1}, {2}, {3})
                    """,
                    [index, 1000L + index, true, "node"],
                    cancellationToken);
            }

            for (var index = 1; index <= degree; index++)
            {
                await host.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "MoveEdges" ("Id", "SourceId", "TargetId", "Label")
                    VALUES ({0}, {1}, {2}, {3})
                    """,
                    [10L + index, 1L, index + 1L, "edge"],
                    cancellationToken);
            }

            await using (var transaction = await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken))
            {
                await Scope(host)
                    .Maintenance()
                    .RebuildAsync(cancellationToken);

                await transaction.CommitAsync(cancellationToken);
            }

            return new State(database, probe, host);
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

    private static MoveContext Context(
        ProviderDatabase database
    ) => database.CreateContext<MoveContext>(options => new MoveContext(options));

    private static GraphScope<long, long, long> Scope(
        MoveContext host
    ) => host
        .Graph<MoveGraph>()
        .InGraph(1L);

    private sealed class MoveContext : DbContext
    {
        public MoveContext(
            DbContextOptions<MoveContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<Node>();
            nodes
                .ToTable("MoveNodes")
                .HasKey(row => row.StorageId);

            nodes
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            nodes
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            var writers = model.Entity<Writer>();
            writers
                .ToTable("MoveNodes")
                .HasKey(row => row.StorageId);

            writers
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            writers
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            writers
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            writers
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            nodes
                .HasOne(row => row.Writer)
                .WithOne(row => row.Graph)
                .HasForeignKey<Node>(row => row.StorageId)
                .IsRequired();

            writers
                .Navigation(row => row.Graph)
                .IsRequired();

            var edges = model.Entity<Edge>();
            edges
                .ToTable("MoveEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Label)
                .HasMaxLength(80);

            edges
                .HasOne(row => row.From)
                .WithMany()
                .HasForeignKey(row => row.SourceId)
                .OnDelete(DeleteBehavior.Restrict);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.TargetId)
                .OnDelete(DeleteBehavior.Restrict);

            model.HasGraph<MoveGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.compact-node-move")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<Node>(node => node
                    .HasNodeKey(row => row.CanonicalId)
                    .WhereSource(row => row.Enabled)
                    .HasData(MoveGraph.NodeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Edges<Edge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .HasData(MoveGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label)));

                graph.Adjacency(storage => storage
                    .ToTables("MoveAdjacency")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()
                    .EnableOnlineRebuild());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MoveGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("move.node");
        internal static GraphData<LabelValue> EdgeData { get; } = new("move.edge");
    }

    private sealed record LabelValue(string Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public bool Enabled { get; set; } = true;
        public string Label { get; set; } = "node";
        public Writer Writer { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Writer
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public bool Enabled { get; set; } = true;
        public string Label { get; set; } = "node";
        public Node Graph { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Id { get; set; }
        public long SourceId { get; set; }
        public long TargetId { get; set; }
        public string Label { get; set; } = "edge";
        public Node From { get; set; } = null!;
        public Node To { get; set; } = null!;
    }

    private sealed record State(
        ProviderDatabase Database,
        ProviderNativeCommandProbe Probe,
        MoveContext Host
    )
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await Host.DisposeAsync();
            }
            finally
            {
                try
                {
                    await Probe.DisposeAsync();
                }
                finally
                {
                    await Database.DisposeAsync();
                }
            }
        }
    }
}
