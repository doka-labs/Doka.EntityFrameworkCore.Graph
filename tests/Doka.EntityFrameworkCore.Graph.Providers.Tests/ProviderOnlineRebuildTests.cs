namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises committed online phases and recovery through the public consumer surface.</summary>
public sealed partial class ProviderOnlineRebuildTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderOnlineRebuildTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Capture stays live across bounded batches, actual Graph writes and an actual Host save.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CommittedOnlineRebuildCapturesInterveningGraphAndHostWrites(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var phases = new List<GraphRebuildPhaseKind>();
        var savedHost = false;

        // Act
        var receipt = await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    phases.Add(phase.Kind);
                    await ExecuteAsync(database, phase, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            cancellation);

                        await Scope(writer)
                            .Mutations()
                            .Edge(20L)
                            .RemoveAsync(cancellation);

                        await Scope(writer)
                            .Mutations()
                            .AddNamedEdgeAsync(500L, new EdgeInput<long>(1, 80), cancellation);

                        await transaction.CommitAsync(cancellation);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Build
                        && !savedHost)
                    {
                        savedHost = true;
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            cancellation);

                        var original = await writer.Edges.SingleAsync(row => row.Id == 30, cancellation);
                        original.Target = 75;
                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellation);
                        await transaction.CommitAsync(cancellation);
                    }
                },
                token);

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        await using var inspection = await caller.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var report = await Scope(caller)
            .Maintenance()
            .ValidateAsync(token);

        var reachable = await Scope(caller)
            .CanReachAsync(1, 80, token);

        var removed = await caller
            .Edges
            .AsNoTracking()
            .AnyAsync(row => row.Id == 20, token);

        var changed = await caller
            .Edges
            .AsNoTracking()
            .SingleAsync(row => row.Id == 30, token);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, phases[0]);
        Assert.True(phases.Count(kind => kind is GraphRebuildPhaseKind.Build) >= 2);
        Assert.Equal(GraphRebuildPhaseKind.Activate, phases[phases.IndexOf(GraphRebuildPhaseKind.Cleanup) - 1]);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, phases[^1]);
        Assert.True(report.IsValid);
        Assert.True(reachable);
        Assert.False(removed);
        Assert.Equal(75L, changed.Target);
    }

    /// <summary>Returning after rollback cannot authorize a dependent build or activation phase.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CallbackReturnAfterRollbackIsNotCommitProof(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var phases = new List<GraphRebuildPhaseKind>();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    phases.Add(phase.Kind);
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    await phase.ExecuteAsync(Scope(host), cancellation);
                    await transaction.RollbackAsync(cancellation);
                },
                token));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], phases);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.NotNull(
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild);
    }

    /// <summary>A swallowed wrong-binding Execute failure still prevents all dependent phases.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task WrongBindingFailureRemainsVisibleWhenTheHostCallbackCatchesIt(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        Exception? caught = null;
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    callbacks++;
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    caught = await Record.ExceptionAsync(() => phase.ExecuteAsync(
                        host
                            .Graph<OtherOnlineGraph>()
                            .InGraph(1L),
                        cancellation));

                    await transaction.RollbackAsync(cancellation);
                },
                token));

        // Assert
        Assert.NotNull(caught);
        Assert.Same(caught, failure);
        Assert.Equal(1, callbacks);
        Assert.Equal(
            GraphRebuildPhaseKind.PrepareCapture,
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild?.FailedPhase);
    }

    /// <summary>Cancellation after committed capture still runs Abort using an independent recovery token.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CanceledForwardWorkDoesNotCancelRequiredCaptureRecovery(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var aborted = false;
        var abortWasCanceled = false;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, phaseToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        aborted = true;
                        abortWasCanceled = phaseToken.IsCancellationRequested;
                    }

                    await ExecuteAsync(database, phase, phaseToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await cancellation.CancelAsync();
                    }
                },
                cancellation.Token));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.True(aborted);
        Assert.False(abortWasCanceled);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    /// <summary>Cleanup failure preserves committed replacement and supports explicit independent recovery.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CleanupFailureReportsActiveReplacementAndExplicitCleanupFinishesIt(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var expected = new InvalidOperationException("Host cleanup was deliberately not dispatched.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw expected;
                    }

                    await ExecuteAsync(database, phase, cancellation);
                },
                token));

        await using var recoveredHost = Context(database);
        var statusBefore = await Scope(recoveredHost)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var statusAfter = await Scope(recoveredHost)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, cancellation) => ExecuteAsync(database, phase, cancellation),
                token);

        // Assert
        Assert.Same(expected, failure);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.ReplacementActive, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, online.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, statusBefore.RequiredPhase);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, statusAfter.Recovery);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, statusAfter.Activation);
    }

    /// <summary>Loss of the observing rental cannot turn a possibly committed activation into false.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task UnavailableActivationObservationRemainsUnknownAndDoesNotDeleteTheReplacement(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var phases = new List<GraphRebuildPhaseKind>();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    phases.Add(phase.Kind);
                    await ExecuteAsync(database, phase, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.Activate)
                    {
                        await caller.DisposeAsync();
                    }
                },
                token));

        await using var current = Context(database);
        var observed = await Scope(current)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var recovered = await Scope(current)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, cancellation) => ExecuteAsync(database, phase, cancellation),
                token);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.Unknown, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, online.Recovery);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, phases);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Cleanup, phases);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, observed.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, observed.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
    }

    /// <summary>New maintenance objects adopt durable capture ownership after the old runner is lost.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task InterruptedCaptureIsRecoveredFromTheDatabaseByNewContextsAndPhaseObjects(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        var interrupted = new InvalidOperationException("The original Host runner is unavailable.");
        var unavailableRecovery = new InvalidOperationException("The original Host recovery runner is unavailable.");
        Exception? failure;

        // Act
        await using (var caller = Context(database))
        {
            failure = await Record.ExceptionAsync(() => Scope(caller)
                .Maintenance()
                .RebuildOnlineAsync(
                    async (phase, cancellation) =>
                    {
                        if (phase.Kind is GraphRebuildPhaseKind.Abort)
                        {
                            throw unavailableRecovery;
                        }

                        await ExecuteAsync(database, phase, cancellation);
                        throw interrupted;
                    },
                    token));
        }

        await using var current = Context(database);
        var observed = await Scope(current)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var recovered = await Scope(current)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, cancellation) => ExecuteAsync(database, phase, cancellation),
                token);

        // Assert
        Assert.Same(interrupted, failure);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(failure!));
        Assert.Contains(unavailableRecovery, info.CleanupFailures);
        Assert.Equal(GraphRecoveryRequirement.Required, info.OnlineRebuild!.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Abort, observed.RequiredPhase);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, recovered.Activation);
    }

    /// <summary>Reusing a single phase poisons its outer result even when the second error is caught.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReusingAPhaseCannotBeHiddenByTheRunner(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        Exception? caught = null;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    await phase.ExecuteAsync(Scope(host), cancellation);
                    caught = await Record.ExceptionAsync(() => phase.ExecuteAsync(Scope(host), cancellation));
                    await transaction.RollbackAsync(cancellation);
                },
                token));

        // Assert
        Assert.IsType<InvalidOperationException>(caught);
        Assert.Same(caught, failure);
        Assert.Equal(
            GraphRebuildPhaseKind.PrepareCapture,
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild?.FailedPhase);
    }

    /// <summary>A compatible phase Host cannot have its stricter mandatory limit bypassed by the caller.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task PhaseHostHardCapsRemainEffectiveInsideTheSharedRebuildBudget(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await using var host = database.CreateContext<OnlineContext>(
                        options => new OnlineContext(
                            new DbContextOptionsBuilder<OnlineContext>(options).EnableServiceProviderCaching(false)
                                .Options),
                        graphOptions: graph => graph.QueryLimits(
                            new GraphQueryOptions
                            {
                                MaxRetainedSearchStates = 0,
                            }));

                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    await phase.ExecuteAsync(Scope(host), cancellation);
                    await transaction.CommitAsync(cancellation);
                },
                token));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    private async Task<ProviderDatabase> CreateAsync(
        string target,
        CancellationToken token,
        bool compact = false
    )
    {
        var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = CleanupContext(database, compact);
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(token);

        for (var index = 1; index <= 80; index++)
        {
            host.Nodes.Add(new OnlineNode { Id = index });

            if (index < 80)
            {
                host.Edges.Add(
                    new OnlineEdge
                    {
                        Id = index,
                        Source = index,
                        Target = index + 1,
                    });
            }
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        await transaction.CommitAsync(token);

        return database;
    }

    private static OnlineContext Context(
        ProviderDatabase database
    ) =>
        database.CreateContext<OnlineContext>(options => new OnlineContext(options));

    private static OnlineContext CleanupContext(
        ProviderDatabase database,
        bool compact
    ) => compact
        ? database.CreateContext<CompactOnlineContext>(options => new CompactOnlineContext(options))
        : Context(database);

    private static GraphScope<long, long, long> Scope(
        OnlineContext host
    ) => host
        .Graph<OnlineGraph>()
        .InGraph(1L);

    private static async Task ExecuteAsync(
        ProviderDatabase database,
        GraphRebuildPhase<long, long, long> phase,
        CancellationToken token
    )
    {
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(phase.RequiredIsolation, token);
        await phase.ExecuteAsync(Scope(host), token);
        await transaction.CommitAsync(token);
    }

    private class OnlineContext : DbContext
    {
        private static readonly ValueConverter<long, string> s_wideReference = new(
            value => value.ToString("D20", CultureInfo.InvariantCulture),
            value => long.Parse(value, CultureInfo.InvariantCulture));

        public OnlineContext(
            DbContextOptions options
        )
            : base(options) { }

        internal DbSet<OnlineNode> Nodes => Set<OnlineNode>();
        internal DbSet<OnlineEdge> Edges => Set<OnlineEdge>();
        protected virtual bool CompactReferences => false;

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<OnlineNode>()
                .ToTable("OnlineNodes")
                .HasKey(row => row.Id);

            model
                .Entity<OnlineNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<OnlineEdge>()
                .ToTable("OnlineEdges")
                .HasKey(row => row.Id);

            model
                .Entity<OnlineEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            if (CompactReferences)
            {
                // WHY: Narrow native long anchors are deliberately reused by production.
                // Broad physical text makes this fixture exercise actual private compact maps
                // while preserving the same typed long graph consumer and exact key values.
                model
                    .Entity<OnlineNode>()
                    .Property(row => row.Id)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Id)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Source)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);

                model
                    .Entity<OnlineEdge>()
                    .Property(row => row.Target)
                    .HasConversion(s_wideReference)
                    .HasMaxLength(64);
            }

            model.HasGraph<OnlineGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.online")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<OnlineNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<OnlineEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage =>
                {
                    storage
                        .ToTables("OnlineAdjacency")
                        .EnableOnlineRebuild();

                    if (CompactReferences)
                    {
                        storage
                            .CompactNodeReferences()
                            .CompactOriginalReferences();
                    }
                });
            });

            model.HasGraph<OtherOnlineGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.online.other")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<OnlineNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<OnlineEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    private sealed class CompactOnlineContext : OnlineContext
    {
        public CompactOnlineContext(
            DbContextOptions<CompactOnlineContext> options
        )
            : base(options) { }

        protected override bool CompactReferences => true;
    }

    private sealed class OnlineGraph : GraphAccess<long, long, long> { }

    private sealed class OtherOnlineGraph : GraphAccess<long, long, long> { }

    private sealed class OnlineNode
    {
        public long Id { get; set; }
    }

    private sealed class OnlineEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
