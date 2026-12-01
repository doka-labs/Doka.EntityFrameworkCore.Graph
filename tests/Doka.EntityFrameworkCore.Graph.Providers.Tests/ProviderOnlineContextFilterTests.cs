namespace Doka.Graph.Providers.Tests;

/// <summary>Checks one actual graph with distinct edge identities under late-bound Host visibility.</summary>
public sealed class ProviderOnlineContextFilterTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderOnlineContextFilterTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Compatible phase contexts must not publish a subset that loses the origin's visible edge.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_OnlinePhaseContextVisibility_CannotEraseOriginContextReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var origin = Context(database, 0);

        bool before;

        await using (var read =
            await origin.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken))
        {
            before = await Adjacency(origin)
                .CanReachAsync(1, 2, cancellationToken);

            await read.CommitAsync(cancellationToken);
        }

        List<GraphRebuildPhaseKind> phases = [];
        var support = Adjacency(origin)
            .Maintenance()
            .InspectSupport(GraphMaintenanceOperation.RebuildOnline);

        // Act
        var failure = await Record.ExceptionAsync(() => Adjacency(origin)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var host = Context(database, 1);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(Adjacency(host), callbackCancellationToken);
                    await transaction.CommitAsync(callbackCancellationToken);
                },
                cancellationToken));

        bool direct;
        bool derived;

        await using (var read =
            await origin.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken))
        {
            direct = await origin
                .Graph<ReferenceGraph>()
                .InGraph(1L)
                .CanReachAsync(1, 2, cancellationToken);

            derived = await Adjacency(origin)
                .CanReachAsync(1, 2, cancellationToken);

            await read.CommitAsync(cancellationToken);
        }

        _output.WriteLine(
            "ONLINE_CONTEXT_FILTER Target={0}; Support={1}; Before={2}; Direct={3}; Derived={4}; "
            + "Failure={5}; Phases={6}",
            target,
            support.Status,
            before,
            direct,
            derived,
            failure?.GetType()
                .Name
            ?? "none",
            string.Join(",", phases));

        // Assert
        Assert.True(before);
        Assert.True(direct);
        Assert.True(derived);
    }

    /// <summary>Independent ordinary calls keep current Host visibility even before any online rebuild.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CountAsync_OrdinaryDifferentContextVisibility_PreservesDirectReferenceReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database, 1);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var physical = await host
            .Edges
            .IgnoreQueryFilters()
            .CountAsync(cancellationToken);

        var visible = await host.Edges.CountAsync(cancellationToken);
        var direct = await host
            .Graph<ReferenceGraph>()
            .InGraph(1L)
            .CanReachAsync(3, 4, cancellationToken);

        var derived = await Adjacency(host)
            .CanReachAsync(3, 4, cancellationToken);

        _output.WriteLine(
            "ORDINARY_CONTEXT_FILTER Target={0}; Physical={1}; Visible={2}; Direct={3}; Derived={4}",
            target,
            physical,
            visible,
            direct,
            derived);

        // Assert
        Assert.Equal(2, physical);
        Assert.Equal(1, visible);
        Assert.True(direct);
        Assert.True(derived);
    }

    private async Task<ProviderDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var origin = Context(database, 0);
        await origin.Database.EnsureCreatedAsync(cancellationToken);
        await using var seed =
            await origin.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

        await Adjacency(origin)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        origin.Nodes.AddRange(
            Enumerable
                .Range(1, 4)
                .Select(id => new FilterNode { Id = id }));

        origin.Edges.AddRange(
            new FilterEdge
            {
                Id = 11,
                Source = 1,
                Target = 2,
                Visibility = 0,
            },
            new FilterEdge
            {
                Id = 12,
                Source = 3,
                Target = 4,
                Visibility = 1,
            });

        await ProviderExplicitKeys.SaveAsync<FilterEdge>(
            origin,
            () => origin.SaveGraphHostChangesAsync(origin.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await seed.CommitAsync(cancellationToken);

        return database;
    }

    private static FilterContext Context(
        ProviderDatabase database,
        int visibility
    ) => database.CreateContext<FilterContext>(options => new FilterContext(options) { Visibility = visibility });

    private static GraphScope<long, long, long> Adjacency(
        FilterContext host
    ) => host
        .Graph<FilteredGraph>()
        .InGraph(1L);

    private sealed class FilterContext : DbContext
    {
        public FilterContext(
            DbContextOptions<FilterContext> options
        )
            : base(options) { }

        internal int Visibility { get; init; }
        internal DbSet<FilterNode> Nodes => Set<FilterNode>();
        internal DbSet<FilterEdge> Edges => Set<FilterEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<FilterNode>()
                .ToTable("FilterNodes")
                .HasKey(row => row.Id);

            model
                .Entity<FilterNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<FilterEdge>()
                .ToTable("FilterEdges")
                .HasKey(row => row.Id);

            model
                .Entity<FilterEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<FilterEdge>()
                .Property(row => row.Visibility)
                .HasDefaultValue(0);

            model
                .Entity<FilterEdge>()
                .HasQueryFilter("host-visibility", row => row.Visibility == Visibility);

            model.HasGraph<FilteredGraph>(graph =>
            {
                graph
                    .HasIdentity("online.context-filter")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<FilterNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<FilterEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage => storage
                    .ToTables("FilterAdjacency")
                    .EnableOnlineRebuild());
            });

            model.HasGraph<ReferenceGraph>(graph =>
            {
                graph
                    .HasIdentity("online.context-filter.reference")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<FilterNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<FilterEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FilteredGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ReferenceGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FilterNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FilterEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public int Visibility { get; set; }
    }
}
