namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks validated single intervals on the fixed-origin native read path.</summary>
public sealed class GraphIntervalClosureTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphIntervalClosureTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_AtIntervalBoundary_ReturnsOnlyAdmittedHops(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var instant = DateTime.UnixEpoch;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        Seed(context);
        context.AddRange(
            new Arc
            {
                Source = 1,
                Target = 2,
                Start = instant,
            },
            new Arc
            {
                Source = 1,
                Target = 3,
                Start = instant.AddDays(-1),
                End = instant,
            },
            new Arc
            {
                Source = 2,
                Target = 4,
                Start = instant,
                End = instant.AddTicks(10),
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var connections = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .AsOf(instant.AddTicks(9))
            .ReachableFrom(1)
            .SelectConnections()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(2, connections.Count);
        Assert.Equal(
            2,
            Assert.Single(connections, connection => connection.IsDirect)
                .Node.Key);

        Assert.Equal(
            4,
            Assert.Single(connections, connection => !connection.IsDirect)
                .Node.Key);

        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("WITH RECURSIVE dg_walk", StringComparison.Ordinal)
                && command.Sql.Contains("_asof", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LongCountAsync_DisconnectedInvalidInterval_PreservesValidation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        Seed(context);
        context.AddRange(
            new Arc
            {
                Source = 1,
                Target = 2,
                Start = DateTime.UnixEpoch,
            },
            new Arc
            {
                Source = 3,
                Target = 4,
                Start = DateTime.UnixEpoch,
                End = DateTime.UnixEpoch,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .AsOf(DateTime.UnixEpoch)
            .ReachableFrom(1)
            .LongCountAsync(cancellationToken));

        // Assert
        Assert.IsType<GraphTimeException>(failure);
    }

    private static void Seed(
        NativeContext context
    )
    {
        context.Add(new NativeGraphInstance { Id = 7 });
        for (var key = 1; key <= 4; key++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = key,
                    Enabled = true,
                });
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalarHost(model);
        model
            .Entity<NativeNode>()
            .HasKey(node => new
            {
                node.GraphId,
                node.Id,
            });

        model
            .Entity<NativeNode>()
            .Ignore(node => node.StorageId);

        model
            .Entity<Arc>()
            .ToTable("IntervalArcs")
            .UseStorageEngine("InnoDB")
            .HasKey(edge => new
            {
                edge.GraphId,
                edge.Source,
                edge.Target,
            });

        model.HasGraph<NativeDirectedGraph>(graph =>
        {
            graph
                .HasIdentity("native.interval")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<Arc>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End)));
        });
    }

    /// <summary>Maps a required start and an optional exclusive end.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Arc
    {
        public long GraphId { get; set; } = 7;
        public long Source { get; set; }
        public long Target { get; set; }
        public DateTime Start { get; set; }
        public DateTime? End { get; set; }
    }
}
