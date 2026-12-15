namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Temporal writes need a mapped destination of the kind they write.</summary>
public sealed class GraphTemporalDestinationTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_fixed = new("fixed");
    private static readonly GraphDurations s_independent = new("independent");
    private static readonly GraphDurations s_frozen = new("frozen");
    private readonly GraphDatabaseFixture _fixture;

    public GraphTemporalDestinationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    internal static GraphDurations FixedDuration => s_fixed;

    /// <summary>
    /// Extending availability that independent Host windows already cover changes nothing, so no graph-owned
    /// destination is needed.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExtendAsync_CoveredByIndependentWindows_IsUnchanged(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var edge = context
            .Graph<DestinationGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(101);

        // Act
        var result = await edge.Availability.ExtendAsync(
            GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
            cancellationToken);

        var windowCount = await WindowCountAsync(context, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, result.Outcome);
        Assert.Equal(1L, windowCount);
    }

    /// <summary>
    /// Extending availability beyond independent Host windows needs new coverage that no graph-owned window source
    /// can hold, so the write is rejected and the Host windows stay unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExtendAsync_NewCoverageWithoutGraphOwnedWindows_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var edge = context
            .Graph<DestinationGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(101);

        // Act
        var failure = await Record.ExceptionAsync(() => edge.Availability.ExtendAsync(
            GraphWindowSet.Create([new GraphTimeWindow(s_start.AddHours(3), s_start.AddHours(4))]),
            cancellationToken));

        var windowCount = await WindowCountAsync(context, cancellationToken);

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, query.Reason);
        Assert.Equal("One graph-owned window destination is required for the new coverage.", query.Message);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(1L, windowCount);
    }

    /// <summary>
    /// A node of a source without an availability declaration is always available; withdrawing part of that
    /// availability has no destination to record it, so the write is rejected even though another node source of the
    /// same graph declares availability.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task WithdrawAsync_OwnerWithoutAvailabilityDeclaration_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var node = context
            .Graph<DestinationGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Node(3);

        // Act
        var failure = await Record.ExceptionAsync(() => node.Availability.WithdrawAsync(
            GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
            cancellationToken));

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, query.Reason);
        Assert.Equal("The owner has no mutable availability declaration.", query.Message);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>
    /// Withdrawing part of a recurrence occurrence must record an exception window; when the rule's exceptions come
    /// only from independent Host rows there is no graph-owned destination, so the write is rejected and the rule and
    /// its exceptions stay unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task WithdrawAsync_RecurrenceWithOnlyIndependentExceptions_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var edge = context
            .Graph<DestinationGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(102);

        // Act
        var failure = await Record.ExceptionAsync(() => edge.Availability.WithdrawAsync(
            GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddMinutes(30))]),
            cancellationToken));

        var storedEnabled = await context
            .Set<Rule>()
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        var cutCount = await context
            .Set<Cut>()
            .LongCountAsync(cancellationToken);

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, query.Reason);
        Assert.Equal("Recurrence withdrawal requires one graph-owned exception destination.", query.Message);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(storedEnabled);
        Assert.Equal(0L, cutCount);
    }

    /// <summary>A per-edge duration with an explicit write destination is replaced in that column.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_ScalarDurationWithWriteDestination_StoresTheDuration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var duration = Durations(context, s_fixed);

        // Act
        var changed = await duration.ReplaceAsync(TimeSpan.FromMinutes(7), cancellationToken);
        var unchanged = await duration.ReplaceAsync(TimeSpan.FromMinutes(7), cancellationToken);

        var storedDuration = await context
            .Set<Edge>()
            .Where(row => row.Id == 101)
            .Select(row => row.Duration)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(7), storedDuration);
    }

    /// <summary>
    /// A duration whose write destination EF does not save after insertion cannot be replaced, because the update
    /// would be dropped or rejected by the Host.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_NonwritableDestination_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var duration = Durations(context, s_frozen);

        // Act
        var failure = await Record.ExceptionAsync(() => duration.ReplaceAsync(
            TimeSpan.FromMinutes(9),
            cancellationToken));

        var storedFrozen = await context
            .Set<Edge>()
            .Where(row => row.Id == 101)
            .Select(row => row.Frozen)
            .SingleAsync(cancellationToken);

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, query.Reason);
        Assert.Equal("A temporal update cannot change an identity or a nonwritable destination.", query.Message);
        Assert.Equal(TimeSpan.FromMinutes(1), storedFrozen);
    }

    /// <summary>A per-edge scalar duration has no sections, so a piecewise profile cannot replace it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceProfileAsync_ScalarDuration_IsRejected(
        string target
    )
    {
        // Act
        var failure = await DurationFailureAsync(target, s_fixed, profile: true);

        // Assert
        Assert.Equal("This duration authority is not a mapped piecewise profile.", failure);
    }

    /// <summary>A piecewise duration has no scalar column, so a constant duration cannot replace it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_PiecewiseDuration_IsRejected(
        string target
    )
    {
        // Act
        var failure = await DurationFailureAsync(target, s_independent, profile: false);

        // Assert
        Assert.Equal("The duration authority has no mapped scalar write destination.", failure);
    }

    /// <summary>
    /// A piecewise duration whose sections all come from independent Host rows has no graph-owned destination for a
    /// replacement profile.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceProfileAsync_OnlyIndependentSections_IsRejected(
        string target
    )
    {
        // Act
        var failure = await DurationFailureAsync(target, s_independent, profile: true);

        // Assert
        Assert.Equal("Profile replacement requires one graph-owned section destination.", failure);
    }

    private async Task<string> DurationFailureAsync(
        string target,
        GraphDurations durations,
        bool profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var duration = Durations(context, durations);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start, s_start.AddHours(1)),
                TimeSpan.FromMinutes(3)),
        ]);

        var failure = await Record.ExceptionAsync(() => profile
            ? duration.ReplaceProfileAsync(replacement, cancellationToken)
            : duration.ReplaceAsync(TimeSpan.FromMinutes(3), cancellationToken));

        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, query.Reason);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            TimeSpan.FromMinutes(1),
            await context
                .Set<Edge>()
                .Where(row => row.Id == 101)
                .Select(row => row.Duration)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            1L,
            await context
                .Set<IndependentSection>()
                .LongCountAsync(cancellationToken));

        return query.Message;
    }

    private static GraphEdgeDurationMutation<long, long, long> Durations(
        DbContext context,
        GraphDurations durations
    ) => context
        .Graph<DestinationGraph>()
        .InGraph(7)
        .Mutations()
        .Edge(101)
        .WithDurations(durations);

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

        await SeedAsync(database, cancellationToken);

        return database;
    }

    internal static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO DestinationGraphs VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO DestinationNodes (GraphId,Id,Start,End) VALUES (7,1,NULL,NULL),(7,2,NULL,NULL)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO DestinationPlainNodes (GraphId,Id) VALUES (7,3)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO DestinationEdges (GraphId,Id,Source,Target,Duration,Frozen)
            VALUES (7,101,1,2,'00:01:00','00:01:00'),(7,102,1,2,'00:01:00','00:01:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO DestinationRules (GraphId,Id,EdgeId,Enabled,Count,Start,End)
            VALUES (7,1,102,1,1,'2026-11-02 10:00:00','2026-11-02 12:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO DestinationSections (Id,GraphId,EdgeId,Start,End,Kind,Duration,`Origin`,`Change`,`Elapsed`)
            VALUES (1,7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00',0,'00:01:00','2026-11-02 10:00:00',0,1)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO DestinationWindows (Id,GraphId,EdgeId,Start,End)
            VALUES (1,7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00')
            """,
            cancellationToken);
    }

    private static async Task<long> WindowCountAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => await context
        .Set<IndependentWindow>()
        .LongCountAsync(cancellationToken);

    internal static void Configure(
        ModelBuilder model
    )
    {
        ConfigureTables(model);
        model.HasGraph<DestinationGraph>(ConfigureGraph);
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("DestinationGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("DestinationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<PlainNode>()
            .ToTable("DestinationPlainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("DestinationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .Property(row => row.Frozen)
            .Metadata
            .SetAfterSaveBehavior(PropertySaveBehavior.Throw);

        model
            .Entity<IndependentWindow>()
            .ToTable("DestinationWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .ToTable("DestinationRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Cut>()
            .ToTable("DestinationCuts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentSection>()
            .ToTable("DestinationSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);
    }

    private static void ConfigureGraph(
        GraphModelBuilder<DestinationGraph> graph
    )
    {
        graph
            .HasIdentity("native.temporal.destinations")
            .IsDirected()
            .IsMultigraph();

        graph.Instances<Population>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<Node>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End)));

        graph.Nodes<PlainNode>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id));

        graph.Edges<Edge>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasEdgeKey(row => row.Id)
            .HasSource(row => row.Source)
            .HasTarget(row => row.Target)
            .Validity(validity => validity
                .MultipleIntervals()
                .Intervals<IndependentWindow>(window => window
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.EdgeId)
                    .HasWindow(row => row.Start, row => row.End))
                .Recurring<Rule>(rule => rule
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.EdgeId)
                    .HasRuleKey(row => row.Id)
                    .WhereSource(row => row.Enabled)
                    .OnClearSet(row => row.Enabled, false)
                    .Read(row => new GraphRecurrence.UtcPeriodic(
                        new GraphTimeWindow(row.Start, row.End),
                        TimeSpan.FromDays(1),
                        new GraphRecurrenceBounds(row.Count, null, null)))
                    .Exceptions<Cut>(cut => cut
                        .HasGraphKey(row => row.GraphId)
                        .HasRuleKey(row => row.RuleId)
                        .HasWindow(row => row.Start, row => row.End))))
            .Durations(
                s_fixed,
                duration => duration
                    .Read(row => row.Duration)
                    .WriteTo(row => row.Duration))
            .Durations(
                s_frozen,
                duration => duration
                    .Read(row => row.Frozen)
                    .WriteTo(row => row.Frozen))
            .Durations(
                s_independent,
                duration => duration.Segments<IndependentSection>(section => section
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.EdgeId)
                    .HasWindow(row => row.Start, row => row.End)
                    .HasKind(row => row.Kind)
                    .HasBaseDuration(row => row.Duration)
                    .HasLinearOrigin(row => row.Origin)
                    .HasLinearRate(row => row.Change, row => row.Elapsed))));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DestinationGraph : GraphAccess<long, long, long>;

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
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PlainNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public TimeSpan Duration { get; set; }
        public TimeSpan Frozen { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentSection
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Duration { get; set; }
        public DateTime Origin { get; set; }
        public long Change { get; set; }
        public long Elapsed { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentWindow
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public bool Enabled { get; set; }
        public long? Count { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Cut
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long RuleId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
