namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphSimpleTemporalHostSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphSimpleTemporalHostSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        SaveGraphHostChangesAsync_Controlled_SaveAddsASimpleOwnerAndConvertedWindowUnderActualEndpointProtection(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO SimpleTemporalGraphs VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO SimpleTemporalNodes (GraphId,Id) VALUES (7,1),(7,2)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var start = new DateTime(
            2026,
            11,
            2,
            10,
            0,
            0,
            DateTimeKind.Utc);

        context.Add(
            new Edge
            {
                Id = 101,
                GraphId = 7,
                Source = 1,
                Target = 2,
            });

        context.Add(
            new Window
            {
                Id = 201,
                GraphId = 7,
                Owner = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed),
                Start = start,
                End = start.AddHours(1),
            });

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var edge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var window = await context
            .Set<Window>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var reachable = await context
            .Graph<SimpleGraph>()
            .InGraph(7)
            .AsOf(start)
            .CanReachAsync(1, 2, cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.Equal(101, edge.Id);
        Assert.Equal(new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed), window.Owner);
        Assert.Equal(start, GraphRelationalFeatureDecoding.StoredUtc(window.Start));
        Assert.True(reachable);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("SimpleTemporalGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("SimpleTemporalNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("SimpleTemporalEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Window>()
            .ToTable("SimpleTemporalWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Window>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<Window>()
            .Property(row => row.Owner)
            .HasConversion(value => Encode(value), value => Decode(value))
            .HasMaxLength(96)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<SimpleGraph>(graph =>
        {
            graph
                .HasIdentity("native.simple.temporal.host")
                .IsDirected();

            graph.Instances<Population>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<Edge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static string Encode(
        SimpleEdgeKey<long> key
    ) => key.Second.ToString(CultureInfo.InvariantCulture)
        + ":"
        + key.First.ToString(CultureInfo.InvariantCulture)
        + ":"
        + ((int)key.Kind).ToString(CultureInfo.InvariantCulture);

    private static SimpleEdgeKey<long> Decode(
        string value
    )
    {
        var parts = value.Split(':');

        return new SimpleEdgeKey<long>(
            long.Parse(parts[1], CultureInfo.InvariantCulture),
            long.Parse(parts[0], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
