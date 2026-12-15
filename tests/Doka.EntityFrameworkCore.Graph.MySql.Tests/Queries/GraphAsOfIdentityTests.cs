namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphAsOfIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphAsOfIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_UndirectedTemporalIdentity_UsesNativeNodeComparisonAndOriginalOrientation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var instant = new DateTime(
            2026,
            11,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(new Population { Id = 7 }, new Population { Id = 8 });
            seed.AddRange(
                new Node
                {
                    GraphId = 7,
                    Key = "Alpha",
                },
                new Node
                {
                    GraphId = 7,
                    Key = "Beta",
                },
                new Node
                {
                    GraphId = 8,
                    Key = "Alpha",
                },
                new Node
                {
                    GraphId = 8,
                    Key = "Beta",
                });

            await seed.SaveChangesAsync(cancellationToken);
            seed.AddRange(
                new Edge
                {
                    GraphId = 7,
                    Id = 1,
                    Source = "ALPHA",
                    Target = "beta",
                    Start = instant,
                    End = instant.AddHours(1),
                    Present = true,
                },
                new Edge
                {
                    GraphId = 8,
                    Id = 2,
                    Source = "Beta",
                    Target = "Alpha",
                    Present = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<UndirectedGraph>()
            .InGraph(7);

        // Act
        var reverse = await graph
            .AsOf(instant)
            .CanReachAsync("BETA", "alpha", cancellationToken);

        var path = await graph
            .AsOf(instant)
            .PathsBetween("beta", "ALPHA")
            .ShortestAsync(cancellationToken);

        var originals = await graph
            .AsOf(instant)
            .Edges
            .ToListAsync(cancellationToken);

        var after = await graph
            .AsOf(instant.AddHours(1))
            .CanReachAsync("Alpha", "beta", cancellationToken);

        // Assert
        Assert.True(reverse);
        Assert.False(after);
        var original = Assert.Single(originals);
        Assert.Equal("Alpha", original.Source);
        Assert.Equal("Beta", original.Target);
        Assert.Equal(GraphPathOutcome.Found, path.Outcome);
        var step = Assert.Single(path.Path!);
        Assert.Equal(original, step.Edge);
        Assert.True(step.IsReversed);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("AsOfIdentityGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("AsOfIdentityNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Key,
            });

        model
            .Entity<Node>()
            .Property(row => row.Key)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_general_ci");

        model
            .Entity<Edge>()
            .ToTable("AsOfIdentityEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .Property(row => row.Source)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_general_ci");

        model
            .Entity<Edge>()
            .Property(row => row.Target)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_general_ci");

        model.HasGraph<UndirectedGraph>(graph =>
        {
            graph
                .HasIdentity("native.asof-identity")
                .IsUndirected()
                .AllowSelfEdges();

            graph.Instances<Population>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<Node>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Key));

            graph.Edges<Edge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.Source)
                .HasTarget(value => value.Target)
                .Validity(validity => validity
                    .SingleInterval(value => value.Start, value => value.End)
                    .HasPresence(value => value.Present)));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UndirectedGraph : GraphAccess<long, string, SimpleEdgeKey<string>>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        public long GraphId { get; set; }
        public string Key { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public bool Present { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
