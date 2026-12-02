namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Writes graph-owned feature rows of a graph whose single instance is a fixed constant.</summary>
public sealed class GraphFixedInstanceFeatureTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    private readonly GraphDatabaseFixture _fixture;

    public GraphFixedInstanceFeatureTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Extending an edge's availability in a fixed-instance graph writes one graph-owned window row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExtendAsync_FixedInstanceEdge_WritesTheGraphOwnedWindow(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var result = await Edge(context, 101L)
            .Availability
            .ExtendAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, result.Outcome);
        var window = await context
            .Set<FixedWindow>()
            .SingleAsync(cancellationToken);

        Assert.Equal((101L, s_start, s_start.AddHours(1)), (window.EdgeId, window.Start, window.End));
    }

    /// <summary>Extending the availability of an absent edge is rejected and writes no window.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExtendAsync_AbsentFixedInstanceEdge_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => Edge(context, 999L)
            .Availability
            .ExtendAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken));

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(
            0,
            await context
                .Set<FixedWindow>()
                .CountAsync(cancellationToken));
    }

    private static GraphEdgeMutation<long, long, long> Edge(
        DbContext context,
        long key
    ) => context
        .Graph<FixedGraph>()
        .InGraph(7L)
        .Structural()
        .Mutations()
        .Edge(key);

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `FixedNodes` (`Id`) VALUES (1),(2)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `FixedEdges` (`Id`,`Source`,`Target`) VALUES (101,1,2)",
            cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<FixedNode>()
            .ToTable("FixedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FixedNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FixedEdge>()
            .ToTable("FixedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FixedEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FixedWindow>()
            .ToTable("FixedWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model.HasGraph<FixedGraph>(graph =>
        {
            graph
                .HasIdentity("fixed.instance.features")
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(7L);

            graph.Nodes<FixedNode>(source => source.HasNodeKey(row => row.Id));
            graph.Edges<FixedEdge>(source => source
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<FixedWindow>(window => window
                        .GraphOwnedRows()
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedWindow
    {
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
