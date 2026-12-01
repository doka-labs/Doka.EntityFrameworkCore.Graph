namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises SCIM-style Host revisions and journals inside the Graph effects-consumption callback.</summary>
public sealed class ProviderHostEffectsSaveTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostEffectsSaveTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Unselected Host fields persist through the same group without creating another graph child.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_EffectsConsumer_SavesUnselectedHostRevisionAndJournal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ConsumerContext>(options => new ConsumerContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<ConsumerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var callbacks = 0;
        long rereadEffects = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, currentCancellationToken) =>
                {
                    await children.AddNamedEdgeAsync(12L, new EdgeInput<long>(2, 3), currentCancellationToken);
                },
                async (effects, currentCancellationToken) =>
                {
                    var changes = await effects.DirectEdges!.ToListAsync(currentCancellationToken);
                    var node = await host.Nodes.SingleAsync(row => row.Id == 2, currentCancellationToken);
                    node.Revision++;
                    host.Journal.Add(
                        new ConsumerJournal
                        {
                            Id = 1,
                            EdgeId = changes[0].Edge.Key,
                            Revision = node.Revision,
                        });

                    await host.SaveGraphHostChangesAsync(
                        async saveCancellationToken =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(saveCancellationToken);
                        },
                        currentCancellationToken);

                    rereadEffects = await effects.DirectEdges.LongCountAsync(currentCancellationToken);
                },
                cancellationToken);

        host.ChangeTracker.Clear();
        var revision = await host
            .Nodes
            .Where(row => row.Id == 2)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var reached = await host
            .Graph<ConsumerGraph>()
            .InGraph(1L)
            .Structural()
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callbacks);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1L, rereadEffects);
        Assert.Equal(1L, revision);
        Assert.Equal(12L, journal.EdgeId);
        Assert.Equal(1L, journal.Revision);
        Assert.Equal(new long[] { 2, 3 }, reached.Order());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Effects consumption cannot modify a selected original even through the Host save API.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_EffectsConsumerSelectedHostWrite_IsRejectedBeforeTheDelegate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ConsumerContext>(options => new ConsumerContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<ConsumerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, currentCancellationToken) =>
                {
                    await children.AddNamedEdgeAsync(12L, new EdgeInput<long>(2, 3), currentCancellationToken);
                },
                async (effects, currentCancellationToken) =>
                {
                    _ = await effects.DirectEdges!.LongCountAsync(currentCancellationToken);

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    var original = await host.Edges.SingleAsync(row => row.Id == 11, currentCancellationToken);
                    original.Target = 3;

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(
                        async saveCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            return await host.SaveChangesAsync(saveCancellationToken);
                        },
                        currentCancellationToken);
                },
                cancellationToken));

        host.ChangeTracker.Clear();
        var originals = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var journals = await host.Journal.LongCountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, rejected.Reason);
        Assert.Equal(0, callbacks);
        var original = Assert.Single(originals);
        Assert.Equal(11L, original.Id);
        Assert.Equal(2L, original.Target);
        Assert.Equal(0L, journals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A post-save Host failure retains its identity and restores Graph, counter and journal.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_EffectsConsumerHostFailure_RestoresChangesAndPreservesTheOuterPrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ConsumerContext>(options => new ConsumerContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Journal.Add(
            new ConsumerJournal
            {
                Id = 99,
                EdgeId = 11,
                Revision = 7,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        var expected = new InvalidOperationException("consumer-after-save");
        var writer = host
            .Graph<ConsumerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, currentCancellationToken) =>
                {
                    await children.AddNamedEdgeAsync(12L, new EdgeInput<long>(2, 3), currentCancellationToken);
                },
                async (effects, currentCancellationToken) =>
                {
                    _ = await effects.DirectEdges!.LongCountAsync(currentCancellationToken);

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    var node = await host.Nodes.SingleAsync(row => row.Id == 2, currentCancellationToken);
                    node.Revision++;

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    host.Journal.Add(
                        new ConsumerJournal
                        {
                            Id = 1,
                            EdgeId = 12,
                            Revision = node.Revision,
                        });

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(
                        async saveCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            await host.SaveChangesAsync(saveCancellationToken);

                            throw expected;
                        },
                        currentCancellationToken);
                },
                cancellationToken));

        host.ChangeTracker.Clear();
        var originals = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var revision = await host
            .Nodes
            .Where(row => row.Id == 2)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var journals = await host
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, callbacks);
        Assert.Equal(11L, Assert.Single(originals));
        Assert.Equal(0L, revision);
        var prefix = Assert.Single(journals);
        Assert.Equal(99L, prefix.Id);
        Assert.Equal(7L, prefix.Revision);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task InitializeAsync(
        ConsumerContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Nodes.AddRange(new ConsumerNode { Id = 1 }, new ConsumerNode { Id = 2 }, new ConsumerNode { Id = 3 });
        host.Edges.Add(
            new ConsumerEdge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            });

        await ProviderExplicitKeys.SaveAsync<ConsumerEdge>(
            host,
            () => host.SaveChangesAsync(cancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();
    }

    private sealed class ConsumerContext : DbContext
    {
        public ConsumerContext(
            DbContextOptions<ConsumerContext> options
        )
            : base(options) { }

        internal DbSet<ConsumerNode> Nodes => Set<ConsumerNode>();
        internal DbSet<ConsumerEdge> Edges => Set<ConsumerEdge>();
        internal DbSet<ConsumerJournal> Journal => Set<ConsumerJournal>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<ConsumerNode>()
                .ToTable("EffectsConsumerNodes")
                .HasKey(row => row.Id);

            model
                .Entity<ConsumerNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ConsumerEdge>()
                .ToTable("EffectsConsumerEdges")
                .HasKey(row => row.Id);

            model
                .Entity<ConsumerEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ConsumerJournal>()
                .ToTable("EffectsConsumerJournal")
                .HasKey(row => row.Id);

            model
                .Entity<ConsumerJournal>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<ConsumerGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.effects-consumer")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                // WHY: SCIM representation revisions belong to the Host. Only Id is a graph role;
                // updating Revision and inserting journal rows must not reopen Graph effects.
                graph.Nodes<ConsumerNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<ConsumerEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConsumerGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConsumerNode
    {
        public long Id { get; set; }
        public long Revision { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConsumerEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConsumerJournal
    {
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public long Revision { get; set; }
    }
}
