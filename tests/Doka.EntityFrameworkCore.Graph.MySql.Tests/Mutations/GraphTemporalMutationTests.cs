namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_profile = new("profile");
    private readonly GraphDatabaseFixture _fixture;

    public GraphTemporalMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    private static void ConfigureAdjacency(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<TemporalGraph>(graph => graph.Adjacency(storage => storage.ToTables("TemporalMutationAdj_")));
    }

    private static void ConfigureVersioned(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<TemporalGraph>(graph => graph
            .PrivateInstanceProofs(proofs => proofs
                .Version()
                .Incarnation()
                .ToTable("TemporalMutationInstanceProofs"))
            .Edges<Edge>(source => source
                .PrivateProofs(proofs => proofs
                    .Version()
                    .Incarnation()
                    .ToTable("TemporalMutationEdgeProofs"))));
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool versions = false,
        bool adjacency = false
    )
    {
        Action<ModelBuilder> configure = adjacency switch
        {
            true => ConfigureAdjacency,
            _ when versions => ConfigureVersioned,
            _ => Configure,
        };

        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO TemporalMutationGraphs VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationNodes (GraphId,Id,Present,Start,End)
            VALUES (7,1,1,NULL,NULL),(7,2,1,NULL,NULL)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO TemporalMutationEdges (GraphId,Id,Source,Target,Payload) VALUES (7,101,1,2,'retained')""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationWindows (GraphId,EdgeId,Start,End)
            VALUES (7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationSections (GraphId,EdgeId,Start,End,Kind,Duration,`Origin`,`Change`,
            `Elapsed`) VALUES (7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00',0,600000000,
            '2026-11-02 10:00:00',0,1)
            """,
            cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("TemporalMutationGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("TemporalMutationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("TemporalMutationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Window>()
            .ToTable("TemporalMutationWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Section>()
            .ToTable("TemporalMutationSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Section>()
            .Property(row => row.Duration)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        model
            .Entity<IndependentWindow>()
            .ToTable("TemporalMutationIndependentWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentSection>()
            .HasBaseType((Type?)null)
            .ToTable("TemporalMutationIndependentSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentSection>()
            .Property(row => row.Duration)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        model
            .Entity<Rule>()
            .ToTable("TemporalMutationRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Cut>()
            .ToTable("TemporalMutationCuts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model.HasGraph<TemporalGraph>(graph =>
        {
            graph
                .HasIdentity("native.temporal.mutations")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Population>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .Validity(validity => validity
                    .SingleInterval(row => row.Start, row => row.End)
                    .HasPresence(row => row.Present)));

            graph.Edges<Edge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.Start, row => row.End))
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
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.Start, row => row.End))))
                .Durations(
                    s_profile,
                    duration => duration
                        .RequireFifo()
                        .Segments<Section>(section => section
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasEdgeKey(row => row.EdgeId)
                            .HasWindow(row => row.Start, row => row.End)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration)
                            .HasLinearOrigin(row => row.Origin)
                            .HasLinearRate(row => row.Change, row => row.Elapsed))
                        .Segments<IndependentSection>(section => section
                            .HasGraphKey(row => row.GraphId)
                            .HasEdgeKey(row => row.EdgeId)
                            .HasWindow(row => row.Start, row => row.End)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration)
                            .HasLinearOrigin(row => row.Origin)
                            .HasLinearRate(row => row.Change, row => row.Elapsed))));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TemporalGraph : GraphAccess<long, long, long>;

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
        public bool Present { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class Section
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
    public sealed class IndependentSection : Section;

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
        public long? Count { get; set; } = 1;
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
