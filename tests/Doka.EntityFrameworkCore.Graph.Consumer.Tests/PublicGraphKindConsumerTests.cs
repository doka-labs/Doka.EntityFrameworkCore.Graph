namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes undirected and mixed graph identity rules without friend-assembly access.</summary>
public sealed class PublicGraphKindConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicGraphKindConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Ensures a reverse undirected claim idempotently while rejecting another claimed structure.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task AddNamedEdgeAsync_Undirected_ReverseEnsureRetainsTheOriginalAndConflictsDoNotReplaceIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = database.CreateContext<KindContext>(options => new KindContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<UndirectedGraph>()
            .InGraph(1L)
            .Structural();

        var writer = graph.Mutations();

        // Act
        var added = await writer.AddNamedEdgeAsync(
            11L,
            new EdgeInput<long>(1, 2, EdgeKind.Undirected),
            cancellationToken);

        var reversed =
            await writer.AddNamedEdgeAsync(11L, new EdgeInput<long>(2, 1, EdgeKind.Undirected), cancellationToken);

        var conflict = await Record.ExceptionAsync(() => writer.AddNamedEdgeAsync(
            11L,
            new EdgeInput<long>(1, 3, EdgeKind.Undirected),
            cancellationToken));

        var originals = await graph.Edges.ToListAsync(cancellationToken);
        var forward = await graph.CanReachAsync(1L, 2L, cancellationToken);
        var backward = await graph.CanReachAsync(2L, 1L, cancellationToken);
        var unrelated = await graph.CanReachAsync(1L, 3L, cancellationToken);
        var reverseSteps = await graph
            .OutgoingOrientedEdgesOf(2L)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, reversed.Outcome);
        Assert.Equal(added.Edge, reversed.Edge);
        Assert.Equal(11L, reversed.Edge.Key);
        Assert.Equal(1L, reversed.Edge.Source);
        Assert.Equal(2L, reversed.Edge.Target);
        Assert.Equal(EdgeKind.Undirected, reversed.Edge.Kind);
        Assert.Equal(
            GraphMutationRejectionReason.IdentityConflict,
            Assert.IsType<GraphMutationRejectedException>(conflict)
                .Reason);

        Assert.Equal(added.Edge, Assert.Single(originals));
        Assert.True(forward);
        Assert.True(backward);
        Assert.False(unrelated);
        var step = Assert.Single(reverseSteps);
        Assert.True(step.IsReversed);
        Assert.Equal(2L, step.From.Key);
        Assert.Equal(1L, step.To.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Keeps directed opposites, an undirected original and parallel named originals independent.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ExecuteAsync_MixedCoexistenceAndNamedParallelDeletion_PreserveOtherOriginals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = database.CreateContext<KindContext>(options => new KindContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<MixedGraph>()
            .InGraph(1L)
            .Structural();

        var writer = graph.Mutations();

        // Act
        var batch = await writer
            .AddNamedEdges(
                new[]
                {
                    new NamedEdgeInput<long, long>(11, new EdgeInput<long>(1, 2, EdgeKind.Directed)),
                    new NamedEdgeInput<long, long>(12, new EdgeInput<long>(2, 1, EdgeKind.Directed)),
                    new NamedEdgeInput<long, long>(13, new EdgeInput<long>(1, 2, EdgeKind.Undirected)),
                    new NamedEdgeInput<long, long>(14, new EdgeInput<long>(1, 2, EdgeKind.Directed)),
                })
            .ExecuteAsync(cancellationToken);

        var before = await graph.Edges.ToListAsync(cancellationToken);
        var removed = await writer
            .Edge(11L)
            .RemoveAsync(cancellationToken);

        var repeatedRemoval = await writer
            .Edge(11L)
            .RemoveAsync(cancellationToken);

        var after = await graph.Edges.ToListAsync(cancellationToken);
        var fromFirst = await graph
            .OutgoingOrientedEdgesOf(1L)
            .ToListAsync(cancellationToken);

        var fromSecond = await graph
            .OutgoingOrientedEdgesOf(2L)
            .ToListAsync(cancellationToken);

        var forward = await graph.CanReachAsync(1L, 2L, cancellationToken);
        var backward = await graph.CanReachAsync(2L, 1L, cancellationToken);
        var unrelated = await graph.CanReachAsync(1L, 3L, cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(4, 0), batch);
        Assert.Equal(
            new long[] { 11, 12, 13, 14 },
            before
                .Select(edge => edge.Key)
                .Order());

        Assert.Equal(3, before.Count(edge => edge.Kind is EdgeKind.Directed));
        Assert.Equal(1, before.Count(edge => edge.Kind is EdgeKind.Undirected));
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, repeatedRemoval.Outcome);
        Assert.Equal(
            new long[] { 12, 13, 14 },
            after
                .Select(edge => edge.Key)
                .Order());

        var opposite = Assert.Single(after, edge => edge.Key == 12L);
        Assert.Equal(2L, opposite.Source);
        Assert.Equal(1L, opposite.Target);
        Assert.Equal(EdgeKind.Directed, opposite.Kind);
        Assert.Equal(
            EdgeKind.Undirected,
            Assert.Single(after, edge => edge.Key == 13L)
                .Kind);

        Assert.Equal(
            EdgeKind.Directed,
            Assert.Single(after, edge => edge.Key == 14L)
                .Kind);

        Assert.Equal(
            new long[] { 13, 14 },
            fromFirst
                .Select(step => step.Edge.Key)
                .Order());

        Assert.Equal(
            new long[] { 12, 13 },
            fromSecond
                .Select(step => step.Edge.Key)
                .Order());

        Assert.True(forward);
        Assert.True(backward);
        Assert.False(unrelated);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static async Task SeedAsync(
        KindContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Nodes.AddRange(new KindNode { Id = 1 }, new KindNode { Id = 2 }, new KindNode { Id = 3 });
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    /// <summary>Declares named undirected originals through an independent graph access type.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UndirectedGraph : GraphAccess<long, long, long>;

    /// <summary>Declares independent directed and undirected named originals in one mixed graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MixedGraph : GraphAccess<long, long, long>;

    /// <summary>Maps separate authoritative edge tables to distinct graph-kind definitions.</summary>
    public sealed class KindContext : DbContext
    {
        public KindContext(
            DbContextOptions<KindContext> options
        )
            : base(options) { }

        /// <summary>Gets the shared authoritative node population.</summary>
        public DbSet<KindNode> Nodes => Set<KindNode>();

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<KindNode>()
                .ToTable("ConsumerKindNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<KindNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<UndirectedEdge>()
                .ToTable("ConsumerUndirectedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<UndirectedEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MixedEdge>()
                .ToTable("ConsumerMixedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<MixedEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder
                .Entity<MixedEdge>()
                .Property(row => row.Kind)
                .HasConversion<byte>();

            modelBuilder.HasGraph<UndirectedGraph>(graph =>
            {
                graph
                    .HasIdentity("consumer.public-undirected")
                    .FixedInstance(1L)
                    .IsUndirected()
                    .IsMultigraph();

                graph.Nodes<KindNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<UndirectedEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });

            modelBuilder.HasGraph<MixedGraph>(graph =>
            {
                graph
                    .HasIdentity("consumer.public-mixed")
                    .FixedInstance(1L)
                    .IsMixed()
                    .IsMultigraph();

                graph.Nodes<KindNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<MixedEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasKind(row => row.Kind));
            });
        }
    }

    /// <summary>Represents a node independently of graph access inheritance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindNode
    {
        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Represents one named undirected original with a stable stored orientation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UndirectedEdge
    {
        /// <summary>Gets or sets the independent edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long Target { get; set; }
    }

    /// <summary>Represents one independent named original carrying its explicit direction kind.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MixedEdge
    {
        /// <summary>Gets or sets the independent edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long Target { get; set; }

        /// <summary>Gets or sets the explicitly mapped edge direction.</summary>
        public EdgeKind Kind { get; set; }
    }
}
