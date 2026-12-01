namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises explicit auxiliary coverage and actual old/current canonical owner inputs.</summary>
public sealed partial class GraphHostAuxiliaryProofTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected native Testcontainers servers.</param>
    public GraphHostAuxiliaryProofTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses each selected native profile for owner-absence and multiple-domain cases.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    /// <summary>Combines each selected server with own-column and declared-parent scope layouts.</summary>
    public static TheoryData<string, bool> Scopes
    {
        get
        {
            var values = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, true);
                values.Add(target.Alias, false);
            }

            return values;
        }
    }

    /// <summary>Exercises every explicitly declared auxiliary family under both scope layouts.</summary>
    public static TheoryData<string, bool, string> Families
    {
        get
        {
            var values = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var ownScope in new[] { true, false })
                {
                    values.Add(target.Alias, ownScope, "window");
                    values.Add(target.Alias, ownScope, "recurrence");
                    values.Add(target.Alias, ownScope, "duration");
                }
            }

            return values;
        }
    }

    /// <summary>Exercises malformed reconstructed ownership independently of actual native data.</summary>
    public static TheoryData<string, string> BrokenOwners
    {
        get
        {
            var values = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, "missing");
                values.Add(target.Alias, "cycle");
                values.Add(target.Alias, "owner-role");
            }

            return values;
        }
    }

    private static void Configure(
        ModelBuilder model,
        bool ownScope,
        bool includeAuxiliary
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        Map<AuxiliaryInstance>("AuxProofInstances");
        model
            .Entity<AuxiliaryInstance>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        Map<AuxiliaryNode>("AuxProofNodes");

        // WHY: Logical owner keys may repeat across graphs. A distinct PK makes the native
        // zero/multiple-domain cases genuine instead of relying on accidental global uniqueness.
        Map<AuxiliaryEdge>("AuxProofEdges");
        Map<AuxiliaryWindow>("AuxProofWindows");
        Map<AuxiliaryRecurrence>("AuxProofRecurrences");
        Map<AuxiliaryDuration>("AuxProofDurations");

        model.HasGraph<AuxiliaryGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<AuxiliaryInstance>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<AuxiliaryNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<AuxiliaryEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.LogicalId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To);

                source.Validity(validity =>
                {
                    validity
                        .MultipleIntervals()
                        .Intervals<AuxiliaryWindow>(window =>
                        {
                            if (ownScope)
                            {
                                window.HasGraphKey(row => row.GraphId);
                            }

                            window
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.Start, row => row.End);
                        });

                    validity.Recurring<AuxiliaryRecurrence>(recurrence =>
                    {
                        if (ownScope)
                        {
                            recurrence.HasGraphKey(row => row.GraphId);
                        }

                        recurrence
                            .HasEdgeKey(row => row.EdgeId)
                            .HasRuleKey(row => row.Id)
                            .OnClearDeleteRow()
                            .Read(row => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(row.Start, row.End),
                                TimeSpan.FromTicks(row.PeriodTicks),
                                default));
                    });
                });

                source.Durations(
                    new GraphDurations("aux-profile"),
                    durations =>
                        durations.Segments<AuxiliaryDuration>(section =>
                        {
                            if (ownScope)
                            {
                                section.HasGraphKey(row => row.GraphId);
                            }

                            section
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.Start, row => row.End)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.Duration);
                        }));
            });

            graph.HasHostReadProof<long>(
                "aux-proof",
                proof =>
                {
                    proof
                        .FromInstance<AuxiliaryInstance>()
                        .Nodes<AuxiliaryNode>()
                        .Edges<AuxiliaryEdge>();

                    if (includeAuxiliary)
                    {
                        proof
                            .Windows<AuxiliaryWindow>()
                            .Windows<AuxiliaryWindow>()
                            .Recurrences<AuxiliaryRecurrence>()
                            .DurationSections<AuxiliaryDuration>();
                    }
                });
        });

        return;

        void Map<TEntity>(
            string table
        )
            where TEntity : class
        {
            model
                .Entity<TEntity>()
                .ToTable(table)
                .UseStorageEngine("InnoDB")
                .HasKey("Id");

            model
                .Entity<TEntity>()
                .Property<long>("Id")
                .ValueGeneratedNever();
        }
    }

    private static async Task SeedAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofInstances` (`Id`,`Version`,`Incarnation`)
            VALUES (7,'initial-owned-by-host',1001)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `AuxProofNodes` (`Id`,`GraphId`) VALUES (1,7),(2,7)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxProofEdges` (`Id`,`LogicalId`,`GraphId`,`From`,`To`) VALUES (11,11,7,1,2)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofWindows` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`)
            VALUES (101,7,11,'2026-01-01','2026-01-03')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofRecurrences` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`PeriodTicks`)
            VALUES (201,7,11,'2026-01-01','2026-01-03',864000000000)
            """,
            cancellationToken);

        // WHY: The recurrence has no count or end bound, so its independent duration must cover every departure.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofDurations` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`Kind`,`Duration`)
            VALUES (301,7,11,NULL,NULL,0,'00:01:00')
            """,
            cancellationToken);
    }

    private static async Task SeedOtherGraphAsync(
        NativeContext context,
        long logicalId,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofInstances` (`Id`,`Version`,`Incarnation`)
            VALUES (8,'other-initial-owned-by-host',2001)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `AuxProofNodes` (`Id`,`GraphId`) VALUES (3,8),(4,8)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxProofEdges` (`Id`,`LogicalId`,`GraphId`,`From`,`To`) VALUES (22,{0},8,3,4)""",
            new object[] { logicalId },
            cancellationToken);

        // WHY: A moved window must retain complete duration coverage in its actual target owner's independent data.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofDurations` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`Kind`,`Duration`)
            VALUES (302,8,{0},NULL,NULL,0,'00:01:00')
            """,
            new object[] { logicalId },
            cancellationToken);
    }

    /// <summary>Retains explicit graph, node and multigraph edge identities.</summary>
    public sealed class AuxiliaryGraph : GraphAccess<long, long, long>;

    /// <summary>Owns the application's opaque version and nonreusing incarnation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryInstance
    {
        /// <summary>Gets or sets its canonical graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its application-managed opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its lifetime token.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies structural endpoints in the actual graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryNode
    {
        /// <summary>Gets or sets its node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies the complete independent owning edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryEdge
    {
        /// <summary>Gets or sets its complete physical storage identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph-scoped logical edge identity, independently of the physical PK.</summary>
        public long LogicalId { get; set; }

        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source endpoint.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target endpoint.</summary>
        public long To { get; set; }
    }

    /// <summary>Stores one actual interval row owned by an edge.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryWindow
    {
        /// <summary>Gets or sets its complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its inclusive UTC lower bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its exclusive UTC upper bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores finite mapped inputs of a structured recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryRecurrence
    {
        /// <summary>Gets or sets its rule and physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its first window's inclusive UTC bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its first window's exclusive UTC bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets its exact positive recurrence period.</summary>
        public long PeriodTicks { get; set; }
    }

    /// <summary>Stores one typed constant duration section.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryDuration
    {
        /// <summary>Gets or sets its complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its inclusive UTC departure bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its exclusive UTC departure bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets the declared section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets its exact constant duration.</summary>
        public TimeSpan Duration { get; set; }
    }
}
