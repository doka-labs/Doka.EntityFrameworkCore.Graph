namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes maintenance and recovery entirely through the public Host-owned contracts.</summary>
public sealed class PublicMaintenanceConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicMaintenanceConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Previews without saving Host changes and rebuilds without committing the Host transaction.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ValidateAsync_ValidationPreviewAndWritePaused_RebuildPreserveHostOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = Scope(host);
        var marker = await host.Markers.SingleAsync(cancellationToken);
        marker.Value = 99;

        // WHY: A real uncommitted Host write makes an implicit commit observable after rollback;
        // the distinct tracked value independently proves Graph never calls Host SaveChanges.
        await host
            .Markers
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 7), cancellationToken);

        var before = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Act
        var validation = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var preview = await graph
            .Maintenance()
            .PlanRebuildAsync(cancellationToken);

        var afterPreview = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var receipt = await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var afterRebuild = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var persistedMarker = await host
            .Markers
            .AsNoTracking()
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        var transactionRetained = ReferenceEquals(transaction, host.Database.CurrentTransaction)
            && transaction.GetDbTransaction()
                .Connection is not null;

        await transaction.RollbackAsync(cancellationToken);
        await using var fresh = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        var committedMarker = await fresh
            .Markers
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(validation.IsValid);
        Assert.Equal(GraphValidationAreas.AllConfigured, validation.RequestedAreas);
        Assert.Equal(
            GraphValidationAreas.Structure | GraphValidationAreas.ConfiguredDerivedStructures,
            validation.ValidatedAreas
            & (GraphValidationAreas.Structure | GraphValidationAreas.ConfiguredDerivedStructures));

        Assert.Equal(GraphRebuildMode.WritePaused, preview.Mode);
        Assert.Equal(GraphRebuildReadiness.Ready, preview.Readiness);
        Assert.Empty(preview.Blockers);

        // WHY: A native preview reports explicit count accuracy without promising extra counting IO.
        // This provider returns unknown counts; actual reachability is verified independently below.
        Assert.Equal(GraphCountAccuracy.Unknown, preview.NodeCount.Accuracy);
        Assert.Null(preview.NodeCount.Value);
        Assert.Equal(GraphCountAccuracy.Unknown, preview.EdgeCount.Accuracy);
        Assert.Null(preview.EdgeCount.Value);
        Assert.Equal(GraphCountAccuracy.Unknown, preview.DerivedEntryCount.Accuracy);
        Assert.Null(preview.DerivedEntryCount.Value);
        Assert.NotEmpty(preview.Targets);
        Assert.Equal(new long[] { 2, 3 }, before.Order());
        Assert.Equal(before.Order(), afterPreview.Order());
        Assert.Equal(before.Order(), afterRebuild.Order());
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.Equal(99, marker.Value);
        Assert.Equal(
            EntityState.Modified,
            host.Entry(marker)
                .State);

        Assert.Equal(7, persistedMarker);
        Assert.Equal(0, committedMarker);
        Assert.True(transactionRetained);
    }

    /// <summary>Runs online phases only in explicit Host transactions and preserves the exact relation.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task RebuildOnlineAsync_Online_RebuildUsesCommittedHostPhasesAndKeepsExactReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var caller = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        var phases = new List<GraphRebuildPhaseKind>();
        var retainedTransactions = new List<bool>();
        var before = await ReadReachabilityAsync(database, cancellationToken);

        // Act
        var receipt = await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) =>
                    RunHostPhaseAsync(database, phase, phases, retainedTransactions, callbackCancellationToken),
                cancellationToken);

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var after = await ReadReachabilityAsync(database, cancellationToken);
        await using var inspection =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        await using var read =
            await inspection.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var validation = await Scope(inspection)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.NotEmpty(receipt.Targets);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, phases[0]);
        Assert.Contains(GraphRebuildPhaseKind.Build, phases);
        Assert.Contains(GraphRebuildPhaseKind.Activate, phases);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, phases[^1]);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, phases);
        Assert.Equal(phases.Count, retainedTransactions.Count);
        Assert.All(retainedTransactions, Assert.True);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.Null(status.RequiredPhase);
        Assert.Equal(new long[] { 2, 3 }, before);
        Assert.Equal(before, after);
        Assert.True(validation.IsValid);
        Assert.Null(caller.Database.CurrentTransaction);
        Assert.Empty(caller.ChangeTracker.Entries());
    }

    /// <summary>Inspects committed activation after cleanup failure and recovers from a fresh public binding.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task RebuildOnlineAsync_CleanupFailure_ExposesRecoveryAndAFreshHostFinishesWithoutReactivation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var caller = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        var expected = new InvalidOperationException("The consumer cannot run its cleanup callback.");
        var committed = new List<GraphRebuildPhaseKind>();
        var retainedTransactions = new List<bool>();
        var recoveryPhases = new List<GraphRebuildPhaseKind>();
        var before = await ReadReachabilityAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw expected;
                    }

                    // WHY: The awaited rebuild completes its phase callbacks and failure cleanup before the database is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await RunHostPhaseAsync(
                        database,
                        phase,
                        committed,
                        retainedTransactions,
                        callbackCancellationToken);
                },
                cancellationToken));

        var boundary = failure is null
            ? null
            : GraphFailures.Inspect(failure)
                ?.OnlineRebuild;

        await using var recovery =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        var pending = await Scope(recovery)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var activeRelation = await ReadReachabilityAsync(database, cancellationToken);
        var recovered = await Scope(recovery)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) =>
                    RunHostPhaseAsync(database, phase, recoveryPhases, retainedTransactions, callbackCancellationToken),
                cancellationToken);

        var after = await ReadReachabilityAsync(database, cancellationToken);
        await using var inspection =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        await using var read =
            await inspection.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var validation = await Scope(inspection)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.NotNull(boundary);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, boundary.FailedPhase);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, boundary.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, boundary.Recovery);
        Assert.Contains(GraphRebuildPhaseKind.Activate, committed);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, pending.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, pending.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, pending.RequiredPhase);
        Assert.NotEmpty(recoveryPhases);
        Assert.All(recoveryPhases, phase => Assert.Equal(GraphRebuildPhaseKind.Cleanup, phase));
        Assert.All(retainedTransactions, Assert.True);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, recovered.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Null(recovered.RequiredPhase);
        Assert.Equal(new long[] { 2, 3 }, before);
        Assert.Equal(before, activeRelation);
        Assert.Equal(before, after);
        Assert.True(validation.IsValid);
        Assert.Null(caller.Database.CurrentTransaction);
        Assert.Null(recovery.Database.CurrentTransaction);
    }

    private static GraphScope<long, long, long> Scope(
        MaintenanceContext host
    ) => host
        .Graph<MaintenanceGraph>()
        .InGraph(1L)
        .Structural();

    private static async Task InitializeAsync(
        ConsumerDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // WHY: Establish complete empty adjacency before its protected Host save. Seeding then
        // uses the same public coordinator and transaction required by later Host mutations.
        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Nodes.AddRange(
            new MaintenanceNode { Id = 1 },
            new MaintenanceNode { Id = 2 },
            new MaintenanceNode { Id = 3 });

        host.Edges.AddRange(
            new MaintenanceEdge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            },
            new MaintenanceEdge
            {
                Id = 12,
                Source = 2,
                Target = 3,
            });

        host.Markers.Add(new MaintenanceMarker { Id = 1 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task RunHostPhaseAsync(
        ConsumerDatabase database,
        GraphRebuildPhase<long, long, long> phase,
        List<GraphRebuildPhaseKind> phases,
        List<bool> retainedTransactions,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction =
            await host.Database.BeginTransactionAsync(phase.RequiredIsolation, cancellationToken);

        await phase.ExecuteAsync(Scope(host), cancellationToken);
        retainedTransactions.Add(
            ReferenceEquals(transaction, host.Database.CurrentTransaction)
            && transaction.GetDbTransaction()
                .Connection is not null);

        // WHY: Successful native phase execution does not own the Host commit. The consumer
        // explicitly completes it before the outer operation verifies the committed transition.
        await transaction.CommitAsync(cancellationToken);
        phases.Add(phase.Kind);
    }

    private static async Task<long[]> ReadReachabilityAsync(
        ConsumerDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var nodes = await Scope(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        return nodes
            .Order()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Declares a public consumer graph with named long identities and online adjacency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceGraph : GraphAccess<long, long, long>;

    /// <summary>Maps Host rows through public graph declarations without internal metadata access.</summary>
    public sealed class MaintenanceContext : DbContext
    {
        public MaintenanceContext(
            DbContextOptions<MaintenanceContext> options
        )
            : base(options) { }

        /// <summary>Gets authoritative node rows.</summary>
        public DbSet<MaintenanceNode> Nodes => Set<MaintenanceNode>();

        /// <summary>Gets independent authoritative originals.</summary>
        public DbSet<MaintenanceEdge> Edges => Set<MaintenanceEdge>();

        /// <summary>Gets unrelated Host state used to prove explicit save ownership.</summary>
        public DbSet<MaintenanceMarker> Markers => Set<MaintenanceMarker>();

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<MaintenanceNode>()
                .ToTable("ConsumerMaintenanceNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MaintenanceEdge>()
                .ToTable("ConsumerMaintenanceEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MaintenanceMarker>()
                .ToTable("ConsumerMaintenanceMarkers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MaintenanceMarker>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<MaintenanceGraph>(graph =>
            {
                graph
                    .HasIdentity("consumer.public-maintenance")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<MaintenanceNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<MaintenanceEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage => storage
                    .ToTables("ConsumerMaintenance")
                    .EnableOnlineRebuild());
            });
        }
    }

    /// <summary>Represents one explicitly identified authoritative node.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceNode
    {
        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Represents one independently identified directed original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceEdge
    {
        /// <summary>Gets or sets the canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long Target { get; set; }
    }

    /// <summary>Represents ordinary Host state outside the graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceMarker
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an unsaved consumer value.</summary>
        public int Value { get; set; }
    }
}
