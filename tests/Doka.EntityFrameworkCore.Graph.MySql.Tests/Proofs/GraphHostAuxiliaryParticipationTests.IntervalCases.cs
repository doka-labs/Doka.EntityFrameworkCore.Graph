namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryParticipationTests
{
    /// <summary>Provides real interval rows whose parent, child or complete physical address differs.</summary>
    public static TheoryData<string, bool, string> IntervalCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var scenarios = new[]
            {
                "member",
                "foreign-parent",
                "filtered-parent",
                "orphan",
                "filtered-child",
                "missing",
            };

            var result = new TheoryData<string, bool, string>();

            foreach (var targetValue in targets)
            {
                foreach (var scenarioValue in scenarios)
                {
                    result.Add(targetValue.Alias, false, scenarioValue);
                    result.Add(targetValue.Alias, true, scenarioValue);
                }
            }

            return result;
        }
    }

    /// <summary>Includes ambiguous rule identities whose first physical parent belongs to another graph.</summary>
    public static TheoryData<string, long, bool> RuleWindowCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var rows = new (long Id, bool Expected)[]
            {
                (201, true),
                (202, false),
                (203, false),
                (204, false),
                (205, false),
                (206, false),
                (207, true),
            };

            foreach (var targetValue in targets)
            {
                for (var row = 0; row < rows.Length; row++)
                {
                    result.Add(targetValue.Alias, rows[row].Id, rows[row].Expected);
                }
            }

            return result;
        }
    }

    /// <summary>Provides valid, foreign, excluded and absent duration owners and child rows.</summary>
    public static TheoryData<string, long, bool> DurationCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, 301, true);
                result.Add(targetValue.Alias, 302, false);
                result.Add(targetValue.Alias, 303, false);
                result.Add(targetValue.Alias, 304, false);
                result.Add(targetValue.Alias, 305, false);
            }

            return result;
        }
    }

    /// <summary>Exercises a Host codec whose stored layout cannot supply server-decomposed endpoints.</summary>
    public static TheoryData<string, long, bool> AtomicOwnerCases
    {
        get
        {
            var result = new TheoryData<string, long, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, 401, true);
                result.Add(targetValue.Alias, 402, true);
                result.Add(targetValue.Alias, 403, false);
                result.Add(targetValue.Alias, 404, false);
                result.Add(targetValue.Alias, 405, false);
                result.Add(targetValue.Alias, 406, false);
                result.Add(targetValue.Alias, 407, false);
            }

            return result;
        }
    }

    /// <summary>Requires an explicit captured parent declaration without widening the child's own coverage.</summary>
    public static TheoryData<string, bool> HeaderUnionCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Provides externally deleted or newly admitted parents under a fixed ordinary RR view.</summary>
    public static TheoryData<string, bool> HistoricalParentCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    private static async Task SeedAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await SeedParentsAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryWindows` (`Id`,`GraphId`,`ParentKey`,`Enabled`,`Start`,`End`)
            VALUES
            (101,7,1,1,NULL,NULL),(102,7,2,1,NULL,NULL),(103,7,3,1,NULL,NULL),(104,7,4,1,NULL,NULL),(105,7,
            1,0,NULL,NULL)
            """,
            cancellationToken);
    }

    private static async Task SeedParentsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        // WHY: These committed real baseline rows precede the tested Host frame. Seeding
        // must not fabricate a selected-proof save permission or bypass the native coordinator.
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxiliaryOwners` (`Id`,`Version`,`Incarnation`) VALUES (7,0,70),(8,0,80)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxiliaryParents` (`Id`,`GraphId`,`NodeKey`,`Enabled`)
            VALUES (11,7,1,1),(21,8,2,1),(31,7,3,0)
            """,
            cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        bool ownGraphScope,
        bool separateProofs = false
    )
    {
        ConfigureParents(model);
        model
            .Entity<Window>()
            .ToTable("AuxiliaryWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Window>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<AuxiliaryGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(window =>
                    {
                        window
                            .HasNodeKey(row => row.ParentKey)
                            .WhereSource(row => row.Enabled)
                            .HasWindow(row => row.Start, row => row.End);

                        if (ownGraphScope)
                        {
                            window.HasGraphKey(row => row.GraphId);
                        }
                    })));

            if (separateProofs)
            {
                graph.HasHostReadProof<long>(
                    "child",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .Windows<Window>());

                graph.HasHostReadProof<long>(
                    "parent",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .HostNodes<Parent>());
            }
            else
            {
                graph.HasHostReadProof<long>(
                    "auxiliary-domain",
                    proof => proof
                        .FromInstance<OwnerEntity>()
                        .HostNodes<Parent>()
                        .Windows<Window>());
            }
        });
    }

    private static void ConfigureParents(
        ModelBuilder model
    )
    {
        model
            .Entity<OwnerEntity>()
            .ToTable("AuxiliaryOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerEntity>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Parent>()
            .ToTable("AuxiliaryParents")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Parent>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Parent>()
            .HasIndex(row => new
            {
                row.GraphId,
                row.NodeKey,
            })
            .IsUnique();
    }

    private static void ConfigureRules(
        ModelBuilder model
    )
    {
        ConfigureParents(model);
        model
            .Entity<Rule>()
            .ToTable("AuxiliaryRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RuleWindow>()
            .ToTable("AuxiliaryRuleWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<RuleGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<OwnerEntity>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Parent>(parent => parent
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.NodeKey)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Recurring<Rule>(rule => rule
                        .HasNodeKey(row => row.ParentKey)
                        .HasRuleKey(row => row.RuleKey)
                        .WhereSource(row => row.Enabled)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FirstFrom, row.FirstUntil),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<RuleWindow>(window => window
                            .HasRuleKey(row => row.RuleKey)
                            .WhereSource(row => row.Enabled)
                            .HasWindow(row => row.Start, row => row.End)))));

            graph.HasHostReadProof<long>(
                "rule-domain",
                proof => proof
                    .FromInstance<OwnerEntity>()
                    .HostNodes<Parent>()
                    .Recurrences<Rule>()
                    .Windows<RuleWindow>());
        });
    }
}
