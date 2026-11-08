namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual native read routes under static and late-bound Host eligibility.</summary>
public sealed partial class GraphDerivedReadEligibilityTests
{
    private static readonly GraphCosts<long> s_cost = GraphCosts.Int64("eligibility-cost");
    private static readonly GraphDurations s_duration = new("eligibility-duration");
    private readonly GraphDatabaseFixture _fixture;

    public GraphDerivedReadEligibilityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs every eligibility shape on each explicitly selected native server.</summary>
    public static TheoryData<string, string> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "static");
                cases.Add(target.Alias, "contextual");
                cases.Add(target.Alias, "pruned");
            }

            return cases;
        }
    }

    /// <summary>All read families preserve current visibility without executing the eligibility probe.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task ActualNativeReadsKeepStaticAdjacencyAndFallBackForContextualInputs(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using (var seed = Context(database, profile, 0))
        {
            await seed.Database.EnsureCreatedAsync(cancellationToken);
            await using var write =
                await seed.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

            await Scope(seed)
                .Maintenance()
                .RebuildAsync(cancellationToken);

            seed.AddRange(new Node { Id = 1 }, new Node { Id = 2 }, new Node { Id = 3 }, new Node { Id = 4 });
            seed.AddRange(
                new Edge
                {
                    Id = 11,
                    Source = 1,
                    Target = 2,
                    Visibility = 0,
                },
                new Edge
                {
                    Id = 12,
                    Source = 3,
                    Target = 4,
                    Visibility = 1,
                });

            await seed.SaveGraphHostChangesAsync(seed.SaveChangesAsync, cancellationToken);
            await write.CommitAsync(cancellationToken);
        }

        await using var host = Context(database, profile, 1);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var first = profile == "static"
            ? 1L
            : 3L;

        var last = first + 1;
        var observations = new List<(bool Found, IReadOnlyList<NativeCommandObservation> Commands)>();

        // Act
        bool eligible;
        int preparationCommands;

        using (database.Probe.Observe())
        {
            eligible = await GraphDerivedReadEligibility.CanUseAsync(
                Scope(host)
                    .Maintenance()
                    .Binding
                    .HostBinding,
                new GraphExecutionScope(
                    new GraphQueryOptions(),
                    timeProvider: default,
                    observations: default,
                    cancellationToken: cancellationToken),
                cancellationToken);

            preparationCommands = database.Probe.Commands.Count;
        }

        var direct = await host
            .Graph<Reference>()
            .InGraph(1L)
            .Structural()
            .CanReachAsync(first, last, cancellationToken);

        for (var family = 0; family < 6; family++)
        {
            using var observation = database.Probe.Observe();
            var found = await ReadAsync(Scope(host), first, last, family, cancellationToken);
            observations.Add((found, database.Probe.Commands));
        }

        // Assert
        Assert.Equal(profile == "static", eligible);
        Assert.Equal(0, preparationCommands);
        Assert.True(direct);
        Assert.All(
            observations,
            observation =>
            {
                Assert.True(observation.Found);
                Assert.DoesNotContain(
                    observation.Commands,
                    command => command.Sql.Contains(
                        "doka-graph-native-input-projection-1",
                        StringComparison.Ordinal));

                if (profile == "static")
                {
                    Assert.Contains(
                        observation.Commands,
                        command => command.Sql.Contains(
                            "EligibilityAdjacency_MultiArc",
                            StringComparison.Ordinal));
                }
                else
                {
                    Assert.DoesNotContain(
                        observation.Commands,
                        command => command.Sql.Contains(
                            "EligibilityAdjacency_",
                            StringComparison.Ordinal));
                }
            });

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static async Task<bool> ReadAsync(
        GraphScope<long, long, long> scope,
        long first,
        long last,
        int family,
        CancellationToken cancellationToken
    )
    {
        var structural = scope.Structural();

        switch (family)
        {
            case 0:
                return await structural.CanReachAsync(first, last, cancellationToken);
            case 1:
                return (await structural
                        .PathsBetween(first, last)
                        .ShortestAsync(cancellationToken)).Outcome
                    is GraphPathOutcome.Found;
            case 2:
                return (await structural
                    .ReachableFrom(first)
                    .ToListAsync(cancellationToken)).Any(node => node.Key == last);
            case 3:
                return (await structural
                    .ReachableFrom(first)
                    .ToPageAsync(
                        new GraphPageRequest.Offset(0, 2, true),
                        cancellationToken)).Items.Any(node => node.Key == last);
            case 4:
                return (await structural
                        .WithCosts(s_cost)
                        .PathsBetween(first, last)
                        .MinimumAsync(cancellationToken)).Outcome
                    is GraphPathOutcome.Found;
            default:
                return (await scope
                    .JourneysBetween(
                        first,
                        last,
                        s_duration,
                        GraphEdgeAvailabilityRule.AtDeparture,
                        JourneyWaiting.Forbidden)
                    .DepartAt(
                        new DateTime(
                            2026,
                            1,
                            1,
                            0,
                            0,
                            0,
                            DateTimeKind.Utc))
                    .EarliestArrivalAsync(cancellationToken)).Exists;
        }
    }

    private static FilterContext Context(
        NativeDatabase database,
        string profile,
        int visibility
    )
    {
        FilterContext context;

        if (profile == "static")
        {
            var options = new DbContextOptionsBuilder<StaticContext>();
            database.ConfigureOptions(options, false, true);
            context = new StaticContext(options.Options);
        }
        else
        {
            var options = new DbContextOptionsBuilder<RuntimeContext>();
            database.ConfigureOptions(options, false, true);
            context = new RuntimeContext(options.Options)
            {
                Visibility = visibility,
                AllVisible = profile == "pruned",
            };
        }

        database.TrackContext(context);

        return context;
    }

    private static GraphScope<long, long, long> Scope(
        FilterContext host
    ) => host
        .Graph<Derived>()
        .InGraph(1L)
        .Structural();

    private abstract class FilterContext : DbContext
    {
        protected FilterContext(
            DbContextOptions options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<Node>()
                .ToTable("EligibilityNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<Node>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Edge>()
                .ToTable("EligibilityEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<Edge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Edge>()
                .Property(row => row.Visibility)
                .HasDefaultValue(0);

            if (this is RuntimeContext runtime)
            {
                model
                    .Entity<Edge>()
                    .HasQueryFilter(
                        "host-visibility",
                        row =>
                            row.Visibility == runtime.Visibility || runtime.AllVisible);
            }
            else
            {
                model
                    .Entity<Edge>()
                    .HasQueryFilter("host-visibility", row => row.Visibility == 0);
            }

            model.HasGraph<Derived>(graph =>
            {
                Configure(graph, "native.eligibility.derived");
                graph.Adjacency(storage => storage.ToTables("EligibilityAdjacency_"));
            });

            model.HasGraph<Reference>(graph => Configure(graph, "native.eligibility.reference"));
        }

        private static void Configure<TGraph>(
            GraphModelBuilder<TGraph> graph,
            string identity
        )
            where TGraph : GraphAccess
        {
            graph
                .HasIdentity(identity)
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Time(_ => { });
            graph.Nodes<Node>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<Edge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Costs(s_cost, cost => cost.Constant(1L))
                .Durations(s_duration, duration => duration.Constant(TimeSpan.FromSeconds(1))));
        }
    }

    private sealed class StaticContext : FilterContext
    {
        public StaticContext(
            DbContextOptions<StaticContext> options
        )
            : base(options) { }
    }

    private sealed class RuntimeContext : FilterContext
    {
        public RuntimeContext(
            DbContextOptions<RuntimeContext> options
        )
            : base(options) { }

        internal int Visibility { get; init; }
        internal bool AllVisible { get; init; }
    }

    private sealed class Derived : GraphAccess<long, long, long> { }

    private sealed class Reference : GraphAccess<long, long, long> { }

    private sealed class Node
    {
        public long Id { get; set; }
    }

    private sealed class Edge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public int Visibility { get; set; }
    }
}
