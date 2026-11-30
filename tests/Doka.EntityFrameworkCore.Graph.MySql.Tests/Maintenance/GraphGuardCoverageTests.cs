namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Uses real corrupted derived relations and native publication interference as maintenance counterexamples.
/// </summary>
public sealed class GraphGuardCoverageTests
{
    private static readonly long[] s_expectedLong1L = [1L];
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly long[] s_expectedLong10L20L20L30L = [10L, 20L, 20L, 30L];
    private static readonly bool[] s_expectedBoolTrueTrueFalseTrue = [true, true, false, true];
    private static readonly long[] s_expectedLong10L = [10L];
    private static readonly long[] s_expectedLong20L = [20L];
    private static readonly long[] s_expectedLong10L20L30L = [10L, 20L, 30L];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphGuardCoverageTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Combines real applicable corruption forms with the selected physical layouts.</summary>
    public static TheoryData<string, string, bool, string> Corruptions
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var corruption in new[]
                            {
                                "missing-arc",
                                "coherent-directed",
                                "coherent-undirected",
                                "incomplete-coverage",
                                "missing-active",
                            })
                        {
                            cases.Add(target.Alias, layout, named, corruption);
                        }

                        if (layout is "nodes" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "withdrawn-isolate");
                            cases.Add(target.Alias, layout, named, "zero-isolate");
                        }

                        if (layout is "originals" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "missing-original-map");
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses every requested layout and both original identity forms.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Retains both forbidden metadata mutations as actual native constraint counterexamples.</summary>
    public static TheoryData<string, string, bool, bool> NativeMetadataConstraints
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Combines every layout with both native metadata publication transitions.</summary>
    public static TheoryData<string, string, bool, bool> MetadataPublications
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Selects each applicable actual local derived writer and removal role.</summary>
    public static TheoryData<string, string, bool, string> LocalDmlFaults
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, "insert-arc");
                        cases.Add(target.Alias, layout, named, "delete-arc");

                        if (named)
                        {
                            cases.Add(target.Alias, layout, named, "delete-owner");
                        }

                        if (layout is "originals" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "delete-map");
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Targets the productive physical drain and both metadata reader families.</summary>
    public static TheoryData<string, string, bool> ReaderFailures
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[] { "drain", "header-unique", "header-row", "generations" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises the two actual protected-node comparison producers.</summary>
    public static TheoryData<string, string, bool> EndpointReaderFailures
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[] { "same-physical", "same-node" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Enumerates each selected native server exactly once.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Combines optional synthetic wrapper read faults with a real native owner cleanup failure.</summary>
    public static TheoryData<string, bool> LiteralReaderFailures
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Uses both installed prefix drift and a genuinely replaced physical primary locator.</summary>
    public static TheoryData<string, bool> NativeIndexAuthorities
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises participating and fully filtered current populations under native primary drift.</summary>
    public static TheoryData<string, bool> CurrentPrimaryPopulations
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Combines a native case alias, a contradiction, and an actual missing point.</summary>
    public static TheoryData<string, string, long> RepeatedScopePoints
    {
        get
        {
            var cases = new TheoryData<string, string, long>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "alpha", 1L);
                cases.Add(target.Alias, "BETA", 1L);
                cases.Add(target.Alias, "alpha", 99L);
            }

            return cases;
        }
    }

    /// <summary>Charges the real text-key facts independently of the immutable source-page budget.</summary>
    public static TheoryData<string, string, int> TextFactBudgetCases
    {
        get
        {
            var cases = new TheoryData<string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "standalone", 4);
                cases.Add(target.Alias, "protected", 8);
                cases.Add(target.Alias, "dependent", 14);
            }

            return cases;
        }
    }

    /// <summary>Pairs a transparent wrapper with one that conceals an actual forbidden self edge.</summary>
    public static TheoryData<string, bool> NativeStructureReaders
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Retains extra graph predicates on a complete physical primary-key point.</summary>
    public static TheoryData<string, string> PhysicalPointScopes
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
                foreach (var mode in new[] { "current", "foreign", "missing" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Pairs a live point origin with the same genuine origin disposed before dependent reading.</summary>
    public static TheoryData<string, bool> SourceDependencyLifetimes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Pairs each native profile with the bounded physical cursor states under repair.</summary>
    public static TheoryData<string, string> ScopedPhysicalPageCases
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
                foreach (var scenario in new[]
                    {
                        "empty",
                        "exhausted",
                        "short",
                        "batches",
                        "insert",
                        "delete",
                    })
                {
                    cases.Add(target.Alias, scenario);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates full maintenance from isolated native source and owner-range lock footprints.</summary>
    public static TheoryData<string, string> AuxiliaryLockPaths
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
                foreach (var path in new[]
                    {
                        "maintenance",
                        "graph-scope",
                        "owner-point",
                        "parent-scope",
                        "parent-page",
                        "parent-suffix",
                    })
                {
                    cases.Add(target.Alias, path);
                }
            }

            return cases;
        }
    }

    /// <summary>Tests virtual and mapped equality against a Host wrapper that returns synthetic true.</summary>
    public static TheoryData<string, bool> SyntheticLiteralResults
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Separates a true isolated cross-table claim from an unrelated graph instance.</summary>
    public static TheoryData<string, bool> IsolatedClaims
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, true);
                cases.Add(target.Alias, false);
            }

            return cases;
        }
    }

    /// <summary>Uses logical collisions, a genuine physical alias and an independent graph control.</summary>
    public static TheoryData<string, string, bool> OriginalClaims
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "named",
                        "directed",
                        "reversed-undirected",
                        "alias",
                        "disjoint",
                    })
                {
                    cases.Add(target.Alias, mode, mode is "alias" or "disjoint");
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises exact declared closure, skipped joins, volatility and a multi-proof union.</summary>
    public static TheoryData<string, string, bool> SourceFootprints
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "covered-nav",
                        "missing-nav",
                        "clock",
                        "dependency-clock",
                        "covered-skip",
                        "missing-skip-join",
                        "union",
                    })
                {
                    cases.Add(target.Alias, mode, mode is "covered-nav" or "covered-skip" or "union");
                }
            }

            return cases;
        }
    }

    /// <summary>Compares the released exclusive projection with its actual previous wide SQL shape.</summary>
    public static TheoryData<string, bool> DrainProjections
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Installed CHECK/FK constraints reject incoherent active tuples before recovery is needed.</summary>
    [Theory]
    [MemberData(nameof(NativeMetadataConstraints))]
    public async Task ExecuteAsync_NativeMetadataConstraints_PreserveTheCompleteActiveCoverageTuple(
        string target,
        string layout,
        bool named,
        bool coverage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, named, cancellationToken);
        var sql = coverage
            ? "UPDATE `Maint_Generation` SET `CoverageValidated` = 0 WHERE `S0` = 7 AND `Generation` = 1"
            : "UPDATE `Maint_Scope` SET `ActiveProof` = 0 WHERE `S0` = 7";

        // Act
        var failure = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            context,
            sql,
            cancellationToken));

        var active = await MaintenanceFixture.ScalarAsync(
            context,
            """SELECT COUNT(*) FROM `Maint_Scope` WHERE `S0` = 7 AND `ActiveGeneration` = 1 AND `ActiveProof` = 1""",
            cancellationToken);

        var covered = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `Maint_Generation`
            WHERE `S0` = 7 AND `Generation` = 1 AND `CoverageValidated` = 1
            """,
            cancellationToken);

        // Assert
        Assert.Equal(
            coverage switch
            {
                true => 1451,
                _ when MySqlTestSessionFacts.IsMariaDb(context) => 4025,
                _ => 3819,
            },
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(1L, active);
        Assert.Equal(1L, covered);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Validation finds actual corruption and rebuild repairs required retained state without changing originals.
    /// </summary>
    [Theory]
    [MemberData(nameof(Corruptions))]
    public async Task RepairAsync_CompleteInspection_FindsCorruptionAndRebuildRestoresEveryRequiredRelation(
        string target,
        string layout,
        bool named,
        string corruption
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, named, cancellationToken);
        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(MaintenanceFixture.NamedGraph)
                : typeof(MaintenanceFixture.SimpleGraph));

        await CorruptAsync(context, binding.Descriptor, named, corruption, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await RepairAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await RepairAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var originals = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintOriginals`",
            cancellationToken);

        var hostNodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes`",
            cancellationToken);

        var covered = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation` WHERE `S0` = 7 AND `CoverageValidated` = 1",
            cancellationToken);

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.Findings > 0);
        Assert.True(result.AfterValid);

        if (corruption is "missing-arc" or "coherent-directed" or "coherent-undirected" or "missing-original-map")
        {
            Assert.True(result.HasEdgeTarget);
        }

        if (corruption is "zero-isolate")
        {
            Assert.True(result.HasNodeTarget);
        }

        Assert.Equal(2L, covered);
        Assert.Equal(4L, originals);
        Assert.Equal(5L, hostNodes);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Removing the actual target after validation cannot publish and preserves an earlier Host prefix.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RebuildAsync_LostTargetDuringPublication_RollsBackOnlyTheOwnedRebuild(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        var interference = new TargetInterference();
        await using var context = database.CreateContext(interceptor: interference);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        interference.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (named)
            {
                await context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
        });

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        var generations = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation`",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        Assert.True(interference.Invoked);
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(1L, prefix);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(rejection)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Coverage and active publication require actual full tuples after reported native success.</summary>
    [Theory]
    [MemberData(nameof(MetadataPublications))]
    public async Task RebuildAsync_SuppressedMetadataPublication_CannotClaimASuccessfulRebuild(
        string target,
        string layout,
        bool named,
        bool header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        var fault = new SuppressedDerivedWrite
        {
            Prefix = header
                ? "UPDATE `Maint_Scope` SET `ActiveGeneration`"
                : "UPDATE `Maint_Generation` SET `CoverageValidated`",
        };

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (named)
            {
                await context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
        });

        fault.Armed = false;
        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        var generations = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation`",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.True(fault.Invoked);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(1L, prefix);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(rejection)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Actual native derived state must agree even when an interceptor fabricates an affected count.</summary>
    [Theory]
    [MemberData(nameof(LocalDmlFaults))]
    public async Task PutOriginalAsync_LocalDerivedPostconditions_RejectSuppressedWritesWithFakeAffectedCounts(
        string target,
        string layout,
        bool named,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        var fault = new SuppressedDerivedWrite();
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, named, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        var operation = OriginalOperation(context, named, stage is "insert-arc");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = stage is "insert-arc"
            ? await InsertOriginalAsync(protection, named, cancellationToken)
            : protection.Originals.Single();

        var arc = protection.Table(
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var selected = stage switch
        {
            "delete-owner" => protection.Table(GraphAdjacencyTableRole.MultiOwner),
            "delete-map" => protection.Table(GraphAdjacencyTableRole.CompactOriginal),
            _ => arc,
        };

        fault.Prefix = $$"""
            {{(stage is "insert-arc"
                ? "INSERT INTO "
                : "DELETE FROM ")}}{{selected.Address}}
            """;

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (stage is "insert-arc")
            {
                await MySqlGraphAdjacencyStore.PutOriginalAsync(
                    protection,
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken);
            }
            else
            {
                await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
                    protection,
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken);
            }
        });

        fault.Armed = false;

        // WHY: Release derived protection before measuring the retained ledger and compensating the rejected
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        var retained = execution.RetainedRecords;
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The derived rejection was lost."),
            CancellationToken.None);

        var restored = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{arc.Address}} WHERE `S0` = 7 AND `Generation` = 1""",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.True(fault.Invoked);
        Assert.Equal(4L, restored);
        Assert.Equal(1L, prefix);
        Assert.Equal(0L, retained);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async ValueTask<MySqlGraphWriteProtection.ProtectedRow> InsertOriginalAsync(
        MySqlGraphWriteProtection protection,
        bool named,
        CancellationToken cancellationToken
    )
    {
        var source = protection.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var creation = await protection.BindOriginalCreationValuesAsync(source, EdgeKind.Directed, cancellationToken)
            ?? throw new InvalidOperationException("The new original lost its actual creation address.");

        var supplied = new Dictionary<IProperty, object?>
        {
            [source.Metadata.FindProperty(nameof(MaintenanceFixture.Original.Enabled))!] = true,
        };

        if (!named)
        {
            supplied.Add(
                source.Metadata.FindProperty(nameof(MaintenanceFixture.Original.StorageId))!,
                Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"));
        }

        var values = GraphMutationValues.CreationValues(source, creation.Values, supplied);
        var table = new MySqlGraphMutationTable(
            source.Metadata,
            protection.Binding.Context.GetService<ISqlGenerationHelper>());

        // WHY: A genuinely new original retains no captured-before map. Native insertion and
        // the existing held-address readback precede compact allocation and the suppressed arc.
        if (await table.InsertAsync(protection, values, cancellationToken) != 1)
        {
            throw new InvalidOperationException("The native original fixture did not insert its one actual row.");
        }

        return await protection.ReadInsertedOriginalAsync(source, creation, cancellationToken);
    }

    private static ProtectedOriginalOperation OriginalOperation(
        NativeContext context,
        bool named,
        bool inserting
    )
    {
        var target = inserting
            ? "lonely"
            : "second";

        var structure = new EdgeInput<string>("first", target, EdgeKind.Directed);

        if (named)
        {
            var binding = context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .Mutations()
                .Binding;

            var request = new GraphEdgeAddRequest<long, string, Guid>(
                binding,
                Guid.Parse(
                    inserting
                        ? "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"
                        : "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                structure,
                default);

            return new ProtectedOriginalOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simple = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var key = new SimpleEdgeKey<string>("first", target, EdgeKind.Directed);
        var addition = new GraphEdgeAddRequest<long, string, SimpleEdgeKey<string>>(simple, key, structure, default);

        return new ProtectedOriginalOperation(
            simple.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, addition, cancellationToken));
    }

    /// <summary>
    /// Native acquisition owners preserve cleanup while genuine reads bypass synthetic catalog wrappers.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReaderFailures))]
    public async Task InspectAsync_AcquisitionReaderCleanup_PreservesTheActualPrimaryAndReleasesOwnedState(
        string target,
        string stage,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var localCancellationToken = new CancellationToken(canceled: true);
        var primary = new OperationCanceledException("Actual acquisition read failed.", localCancellationToken);
        var cleanup = new IOException("Actual acquisition reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            stage,
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, true, cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        var commands = database.Probe.Commands.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        // WHY: Native catalog and range drains bypass Host ReadAsync wrappers. The returned
        // EF owner still disposes independently, so only that real cleanup fault is primary here.
        var nativeRead = stage is "header-unique" or "drain";
        Assert.Same(
            nativeRead || cleanupOnly
                ? cleanup
                : primary,
            failure);

        Assert.Equal(localCancellationToken, primary.CancellationToken);

        if (nativeRead)
        {
            Assert.Equal(0, fault.Reader?.ReadCalls);
        }

        if (nativeRead || cleanupOnly)
        {
            Assert.Empty(recorded);
        }
        else
        {
            Assert.Same(cleanup, Assert.Single(recorded));
        }

        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Compares real captured nodes and originals while preserving independent reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(EndpointReaderFailures))]
    public async Task LocalAsync_ProtectedEndpointComparison_RetainsPrimaryCleanupAndSnapshotOwnership(
        string target,
        string stage,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = stage is "same-physical"
            ? await CreateAliasDatabaseAsync(target, cancellationToken)
            : await MaintenanceFixture.CreateAsync(_servers, target, "both", true, cancellationToken);

        var localCancellationToken = new CancellationToken(canceled: true);
        var primary =
            new OperationCanceledException("Actual protected endpoint comparison failed.", localCancellationToken);

        var cleanup = new IOException("Actual protected endpoint reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            stage,
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (stage is not "same-physical")
        {
            await InitializeAsync(context, true, cancellationToken);
        }

        var binding = stage is "same-physical"
            ? context
                .Graph<AliasGraph>()
                .InGraph(7L)
                .Mutations()
                .Binding
            : context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .Mutations()
                .Binding;

        var request = new GraphEdgeAddRequest<long, string, Guid>(
            binding,
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            new EdgeInput<string>("first", "second", EdgeKind.Directed),
            default);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        var protection = stage is "same-node"
            ? await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken)
            : null;

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (protection is null)
            {
                protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
            }
            else
            {
                var original = protection.Originals.Single();
                await protection.RequireClaimedStructureAsync(original, EdgeKind.Directed, cancellationToken);
            }
        });

        fault.Armed = false;
        protection?.Dispose();
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        Assert.Same(
            cleanupOnly
                ? cleanup
                : primary,
            failure);

        if (cleanupOnly)
        {
            Assert.Empty(recorded);
        }
        else
        {
            Assert.Same(cleanup, Assert.Single(recorded));
        }

        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A real extra native unique constraint rejects before the independent reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task InspectAsync_NativeHeaderConstraintRejection_SurvivesIndependentReaderDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var cleanup = new IOException("Actual header-constraint reader cleanup failed.");
        var fault = new AcquisitionReaderFault("header-unique", null, cleanup, database.Target.IsMariaDb);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var role = binding.Descriptor.Adjacency!.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Scope);
        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The native header fixture lost its actual mapped entity.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var primary = metadata.FindPrimaryKey()
            ?? throw new InvalidOperationException("The native header fixture lost its actual primary key.");

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            ALTER TABLE {{table.Address}} ADD UNIQUE INDEX `extra_native_header_constraint`
            ({{string.Join(", ", primary.Properties.Select(property => table.Column(property)))}})
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native rejection was lost."),
            CancellationToken.None);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.Same(cleanup, Assert.Single(recorded));
        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0, fault.Reader?.ReadCalls);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Synthetic catalog rows and nonunique modeled locators cannot certify native paging.</summary>
    [Theory]
    [MemberData(nameof(NativeIndexAuthorities))]
    public async Task QualifyIndexAsync_NativeIndexAuthority_RequiresActualPrefixAndCompleteUniquePrimary(
        string target,
        bool primary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var forged = new SyntheticIndexColumns();
        await using var context = database.CreateContext(
            interceptor: primary
                ? null
                : forged);

        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(LiteralGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var graph = source.GraphKey!.Properties.Single()
            .Metadata;

        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(source.Metadata, helper);

        if (primary)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""CREATE INDEX `Maint_TestLocator` ON {{table.Address}} (`StorageId`)""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{table.Address}} DROP PRIMARY KEY, ADD PRIMARY KEY (`GraphId`, `Id`,
                `StorageId`)
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('11111111111111111111111111111111'), 7, 'second', 1, 'ok')
                """,
                cancellationToken);
        }
        else
        {
            foreach (var index in source
                .Metadata
                .GetIndexes()
                .Where(index => index.Properties[0] == graph))
            {
                var name = index.GetDatabaseName()
                    ?? throw new InvalidOperationException("The fixture index has no actual database name.");

                forged.Expected.Add(
                    name,
                    index
                        .Properties
                        .Select(property => property.GetColumnName(table.Store)!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());

                var changed = index.Properties.Count == 1
                    ? locator.ToArray()
                    : index
                        .Properties
                        .Skip(1)
                        .Concat(index.Properties.Take(1))
                        .ToArray();

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""DROP INDEX {{helper.DelimitIdentifier(name)}} ON {{table.Address}}""",
                    cancellationToken);

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""
                    CREATE {{(index.IsUnique
                        ? "UNIQUE "
                        : string.Empty)}}INDEX {{helper.DelimitIdentifier(name)}} ON {{table.Address}}
                    ({{string.Join(", ", changed.Select(property => table.Column(property)))}})
                    """,
                    cancellationToken);
            }

            if (forged.Expected.Count == 0)
            {
                throw new InvalidOperationException("The fixture has no installed graph-prefix index to change.");
            }
        }

        var actual = await MaintenanceFixture.ScalarAsync(
            context,
            primary
                ? "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7"
                : """
                SELECT COUNT(*)
                FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'MaintNodes' AND SEQ_IN_INDEX = 1 AND
                COLUMN_NAME = 'GraphId'
                """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        forged.Armed = true;
        var visited = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (!primary)
            {
                _ = await MySqlGraphNativeIndexQualification.QualifyIndexAsync(
                    frame,
                    table,
                    [graph],
                    cancellationToken);

                return;
            }

            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                source.Metadata,
                new Dictionary<IProperty, object?> { [graph] = 7L },
                cancellationToken);

            using var cursor = range.OpenCursor(locator);

            while (true)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    break;
                }

                visited += page.Count;
            }
        });

        forged.Armed = false;
        await frame.CompensateAsync(
            failure ?? new IOException("The old native qualification was falsely admitted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            primary
                ? 2L
                : 0L,
            actual);

        Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(0, visited);

        if (!primary)
        {
            Assert.True(forged.Applied);
            Assert.True(forged.Reader?.InnerDisposed);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Requires a real complete locator certificate even when ordinary participation is empty.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task InspectAsync_CurrentSource_RequiresActualCompletePrimaryBeforeAnyPageOrEmptyResult(
        string target,
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(LiteralGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""CREATE INDEX `Maint_TestLocator` ON {{table.Address}} (`StorageId`)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            ALTER TABLE {{table.Address}} DROP PRIMARY KEY, ADD PRIMARY KEY (`GraphId`, `Id`, `StorageId`)
            """,
            cancellationToken);

        var enabled = visible
            ? "1"
            : "0";

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', {{enabled}}, 'ok'),
            (UNHEX('11111111111111111111111111111111'), 7, 'second', {{enabled}}, 'ok')
            """,
            cancellationToken);

        var actual = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7",
            cancellationToken);

        var participating = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Enabled` = 1",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var pages = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                cancellationToken);

            using var current = maintenance.OpenSource(source);
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is not null)
            {
                pages++;
            }
        });

        await frame.CompensateAsync(
            failure
            ?? new IOException("The changed current-source primary was falsely admitted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(2L, actual);
        Assert.Equal(
            visible
                ? 2L
                : 0L,
            participating);

        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(0, pages);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Uses actual column comparisons while preserving a real first point or gap read.</summary>
    [Theory]
    [MemberData(nameof(RepeatedScopePoints))]
    public async Task ReadAsync_FirstSourcePoint_PreservesRepeatedScopeNativeMeaning(
        string target,
        string addressScope,
        long id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: One held text-key witness costs two records beside the three-record source page.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindAddress(
            frame,
            source,
            GraphInstanceKey.Of("ALPHA"),
            [tenant, key],
            [addressScope, id],
            MySqlGraphWriterLock.Share);

        var count = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;
        });

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(failure ?? new IOException("The point control completed."), CancellationToken.None);

        // Assert
        if (addressScope is "BETA")
        {
            Assert.Equal(
                GraphQueryFailureReason.InvalidRequest,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Equal(0, count);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                id == 1L
                    ? 1
                    : 0,
                count);
        }

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves independent caller addresses beneath the actual complete source-scope receipt.</summary>
    [Theory]
    [MemberData(nameof(RepeatedScopePoints))]
    public async Task ReadAsync_ProtectedSourcePoint_PreservesRepeatedScopeNativeMeaning(
        string target,
        string addressScope,
        long id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,1),('BETA',1,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var oracle = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        oracle.Transaction = transaction.GetDbTransaction();
        oracle.CommandText = """
        SELECT COUNT(*)
        FROM `SourceControlNodes`
        WHERE `Tenant` = 'ALPHA' AND `Tenant` = @address AND `Id` = @id AND `Enabled` = 1
        """;

        var nativeAddress = oracle.CreateParameter();
        nativeAddress.ParameterName = "address";
        nativeAddress.DbType = DbType.String;
        nativeAddress.Value = addressScope;
        oracle.Parameters.Add(nativeAddress);
        var nativeId = oracle.CreateParameter();
        nativeId.ParameterName = "id";
        nativeId.DbType = DbType.Int64;
        nativeId.Value = id;
        oracle.Parameters.Add(nativeId);
        var nativeCount = Convert.ToInt64(
            await oracle.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: All three core text-key witnesses cost six records beside the three-record source page.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 9 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindAddress(
            maintenance.Protection,
            source,
            [tenant, key],
            [addressScope, id],
            MySqlGraphWriterLock.Share);

        var count = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;
        });

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure ?? new IOException("The protected point control completed."),
            CancellationToken.None);

        // Assert
        // WHY: The completed owner scope protects ALPHA independently. Its current query keeps
        // the caller address ANDed under native collation, even when a BETA row has the same local ID.
        Assert.Equal(
            addressScope is "alpha" && id == 1L
                ? 1L
                : 0L,
            nativeCount);

        Assert.Null(failure);
        Assert.Equal(nativeCount, count);

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Required live text facts cannot be uncharged to publish a nonempty source result.</summary>
    [Theory]
    [MemberData(nameof(TextFactBudgetCases))]
    public async Task BindAddress_TextSourceFacts_ExhaustTheExplicitIncrementalBudget(
        string target,
        string route,
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = maximum },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var published = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (route is "standalone")
            {
                using var root = MySqlGraphWriterSourceQuery.BindAddress(
                    frame,
                    source,
                    GraphInstanceKey.Of("ALPHA"),
                    [tenant, key],
                    ["ALPHA", 1L],
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 1, cancellationToken);
                published += rows?.Count ?? 0;

                return;
            }

            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                "ALPHA",
                cancellationToken);

            if (route is "protected")
            {
                using var root = MySqlGraphWriterSourceQuery.BindAddress(
                    maintenance.Protection,
                    source,
                    [tenant, key],
                    ["ALPHA", 1L],
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 1, cancellationToken);
                published += rows?.Count ?? 0;

                return;
            }

            using var current = maintenance.OpenSource(source);
            using var origin = await current.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine dependency origin is absent.");

            await origin.EnsureNativeRelationAsync(cancellationToken);
            var relation = origin.NativeRelation;
            var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
            var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
            var equal = GraphRelationalProjection.Equal(
                GraphRelationalProjection.Property(row, key),
                GraphRelationalProjection.Property(parent, key));

            var participation = Expression.Lambda(
                MySqlGraphSourceQuery.Any(
                    relation.Query,
                    Expression.Lambda(equal, parent)),
                row);

            using var dependent = maintenance.OpenFeatureSource(
                source,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
                participation,
                MySqlGraphNativeReadDependency.FromPoints(relation));

            using var page = await dependent.ReadAsync(1, cancellationToken);
            published += page?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The explicit source budget was not exhausted."),
            CancellationToken.None);

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.Equal(0, published);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Records the actual retained source facts and every native page/relation stage.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task Sum_TextSourceFactLedgerRecordsThe_CompleteAcquisitionAndPageFootprint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;
        var plans = binding
            .Descriptor
            .Sources
            .Select(candidate =>
            {
                var columns = MySqlGraphPhysicalReadBasis.RequiredColumns(binding, candidate);
                var table = StoreObjectIdentifier.Create(candidate.Metadata, StoreObjectType.Table)
                    ?? throw new InvalidOperationException("The actual source plan has no table.");

                return new
                {
                    candidate.Kind,
                    candidate.Path,
                    table.Name,
                    Columns = columns
                        .Select(property => new
                        {
                            property.Name,
                            Column = property.GetColumnName(table),
                        })
                        .ToArray(),
                    Records = columns.Count == 0
                        ? 0
                        : 1 + columns.Count,
                };
            })
            .ToArray();

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        Log("planned");

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            Assert.Equal(6, plans.Sum(plan => plan.Records));
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                "ALPHA",
                cancellationToken);

            Log("acquired");
            Assert.Equal(6L, execution.RetainedRecords);
            Assert.Equal(9L, execution.PeakRetainedRecords);
            using var current = maintenance.OpenSource(source);
            using var origin = await current.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine ledger origin is absent.");

            Log("origin");
            Assert.Equal(9L, execution.RetainedRecords);
            Assert.Equal(9L, execution.PeakRetainedRecords);
            await origin.EnsureNativeRelationAsync(cancellationToken);
            Log("relation");
            Assert.Equal(12L, execution.RetainedRecords);
            Assert.Equal(12L, execution.PeakRetainedRecords);
            var relation = origin.NativeRelation;
            var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
            var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
            var equal = GraphRelationalProjection.Equal(
                GraphRelationalProjection.Property(row, key),
                GraphRelationalProjection.Property(parent, key));

            var participation = Expression.Lambda(
                MySqlGraphSourceQuery.Any(
                    relation.Query,
                    Expression.Lambda(equal, parent)),
                row);

            using var dependent = maintenance.OpenFeatureSource(
                source,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
                participation,
                MySqlGraphNativeReadDependency.FromPoints(relation));

            using var page = await dependent.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine dependent ledger page is absent.");

            Log("dependent");
            Assert.Equal(15L, execution.RetainedRecords);
            Assert.Equal(15L, execution.PeakRetainedRecords);
        });

        Log("cleanup");
        await frame.CompensateAsync(
            failure ?? new IOException("The actual ledger completed."),
            CancellationToken.None);

        Log("completed");

        // Assert
        Assert.Null(failure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());

        void Log(
            string stage
        ) => _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Stage = stage,
                    RequiredColumns = plans,
                    Retained = execution.RetainedRecords,
                    Peak = execution.PeakRetainedRecords,
                }));
    }

    /// <summary>Native metadata locks remain real for an empty or fully filtered source table.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task
        AcquireMetadataLocatorAsync_MetadataOnlySourceLocator_HoldsRealTransactionMetadataWithoutDataPermission(
            string target,
            bool filtered
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        if (filtered)
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('Alpha',1,0)""",
                cancellationToken);
        }

        var actual = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlNodes`",
            cancellationToken);

        var participating = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlNodes` WHERE `Enabled` = 1",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var edge = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var scope = edge.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var engine = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            edge.Metadata,
            new Dictionary<IProperty, object?> { [scope] = "Alpha" },
            cancellationToken);

        var table = new MySqlGraphMutationTable(node.Metadata, host.GetService<ISqlGenerationHelper>());
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(competitor, "SET SESSION lock_wait_timeout = 1", cancellationToken);

        // Act
        var locator = await MySqlGraphWriteProtection.AcquireMetadataLocatorAsync(frame, table, cancellationToken);
        locator.RequireCurrent(frame, table);
        var blocked = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `BeforeRelease` int NULL",
            cancellationToken));

        await frame.CompensateAsync(new IOException("End the metadata-only control."), CancellationToken.None);

        // WHY: Record.Exception completes this stale-authority check before the frame is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var stale = Record.Exception(() => locator.RequireCurrent(frame, table));
        var retained = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `AfterSavepoint` int NULL",
            cancellationToken));

        // WHY: Release Graph maintenance/frame ownership before the Host transaction is ended and a competing DDL
        // writer is retried.
        // ReSharper disable once DisposeOnUsingVariable
        engine.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        var released = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlNodes` ADD COLUMN `AfterTransaction` int NULL",
            cancellationToken));

        // Assert
        Assert.Equal(
            filtered
                ? 1L
                : 0L,
            actual);

        Assert.Equal(0L, participating);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(retained)
                .Number);

        Assert.IsType<InvalidOperationException>(stale);
        Assert.Null(released);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Replays the protected native scope instead of calling a changed graph converter.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadAsync_CurrentSource_ReplaysTheActualProtectedScopeWithoutGraphKeyReencoding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new SourceScopeCodec();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('BETA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "LOGICAL",
            cancellationToken);

        var capturedCalls = codec.Calls;
        codec.NativeScope = "BETA";
        using var current = maintenance.OpenSource(source);
        List<long> ids = [];

        // Act
        while (true)
        {
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is null)
            {
                break;
            }

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], source.Metadata.FindProperty("Id")!)!);
            }
        }

        var conversions = codec.Calls - capturedCalls;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("End the captured scope control."), CancellationToken.None);

        // Assert
        Assert.Equal(s_expectedLong1L, ids);
        Assert.Equal(0, conversions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Requires authentic native structural flags despite a replaced EF result reader.</summary>
    [Theory]
    [MemberData(nameof(NativeStructureReaders))]
    public async Task ValidateAsync_NativeStructuralFlags_CannotBeForgedByAHostReader(
        string target,
        bool forge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var synthetic = new SyntheticStructureResult(forge);
        await using var host = database.CreateContext(interceptor: synthetic);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('ALPHA',10,1,1)""",
            cancellationToken);

        var nativeSelf = await MaintenanceFixture.ScalarAsync(
            host,
            """SELECT (`From` <=> `To`) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` = 10""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<SourceControlGraph>()
            .InGraph("ALPHA");

        Assert.ThrowsAny<GraphException>(() => GraphArcSet.Create(
            GraphBinding.Create(host, typeof(SourceControlGraph))
                .Descriptor.Rules,
            EdgeKind.Directed,
            true));

        using var observation = database.Probe.Observe();

        // Act
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, nativeSelf);
        Assert.False(report.IsValid);
        Assert.Contains(report.Findings, finding => finding.Code is GraphValidationCode.EdgeIdentity);
        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        var reader = Assert.IsType<MaintenanceReader>(synthetic.Reader);
        Assert.True(reader.InnerDisposed);
        if (forge)
        {
            Assert.Equal(0, reader.ReadCalls);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Uses the actual PRIMARY access path without dropping an extra mapped graph coordinate.</summary>
    [Theory]
    [MemberData(nameof(PhysicalPointScopes))]
    public async Task BindAddress_CompletePhysicalPoint_KeepsItsAdditionalGraphScope(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, physicalPointIdentity: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """
            INSERT INTO `SourceControlNodes` (`Partition`, `Id`, `Tenant`, `Enabled`)
            VALUES (1,10,'ALPHA',1),(2,20,'BETA',1)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var address = mode is "foreign"
            ? new object?[] { 2L, 20L }
            : new object?[]
            {
                1L,
                mode is "missing"
                    ? 999L
                    : 10L,
            };

        using var observation = database.Probe.Observe();
        int count;

        // Act
        using (var root = MySqlGraphWriterSourceQuery.BindAddress(
            frame,
            source,
            GraphInstanceKey.Of("ALPHA"),
            locator,
            address,
            MySqlGraphWriterLock.Share))
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);
            count = rows?.Count ?? 0;

            if (rows is { Count: > 0 })
            {
                Assert.Equal(10L, root.Value(rows[0], source.Metadata.FindProperty(nameof(SourceControlNode.Id))!));
            }
        }

        await frame.CompensateAsync(
            new IOException("End the complete physical point control."),
            CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "Partition", nameof(SourceControlNode.Id) }, locator.Select(property => property.Name));
        Assert.Equal(
            mode is "current"
                ? 1
                : 0,
            count);

        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains(
                    $$"""
                    FROM `SourceControlNodes` {{(database.Target.IsMariaDb
                        ? "FORCE INDEX"
                        : "USE INDEX")}} (`PRIMARY`)
                    """,
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Tenant`", StringComparison.Ordinal)
                && command.Sql.Contains("`Partition`", StringComparison.Ordinal)
                && command.Sql.Contains("`Id`", StringComparison.Ordinal));

        Assert.True(boundary.MarkerCreationAttempted);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Rejects replay transport through another mapping before native dispatch.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task MatchMappedAsync_CapturedSourceScope_ReplayRequiresTheExactOriginalMapping(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA')",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            cancellationToken);

        var table = new MySqlGraphMutationTable(source.Metadata, host.GetService<ISqlGenerationHelper>());
        var scope = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var mapping = scope.GetRelationalTypeMapping();
        var clone = mapping.Clone(
                mappingInfo: null,
                providerValueComparer: mapping.ProviderValueComparer)
            ?? throw new InvalidOperationException("The replay control has no cloned native mapping.");

        var prefix = maintenance.Protection.TryRequireSourceScope(source)
            ?? throw new InvalidOperationException("The replay control has no acquired source scope.");

        var captured = prefix
            .BindValues(frame, table)[scope];

        using var observation = database.Probe.Observe();
        var commands = database.Probe.Commands.Count;

        // Act
        var wrongMapping = await Record.ExceptionAsync(async () =>
        {
            _ = await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
                frame,
                clone,
                null,
                captured,
                "ALPHA",
                cancellationToken);
        });

        var wrongProperty = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                source.Metadata,
                new Dictionary<IProperty, object?>
                {
                    [source.Metadata.FindProperty(nameof(SourceControlNode.Id))!] = captured,
                },
                cancellationToken);
        });

        var afterRejected = database.Probe.Commands.Count;
        var accepted = await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
            frame,
            mapping,
            null,
            captured,
            "ALPHA",
            cancellationToken);

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("End the native replay mapping control."), CancellationToken.None);

        // Assert
        Assert.NotSame(mapping, clone);
        Assert.Equal(mapping.StoreType, clone.StoreType);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongMapping)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongProperty)
                .Reason);

        Assert.DoesNotContain(
            database
                .Probe
                .Commands
                .Skip(commands)
                .Take(afterRejected - commands),
            command => command.Sql.Contains($$"""FROM {{table.Address}}""", StringComparison.Ordinal));

        Assert.True(accepted);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Rejects a revoked actual owner-page relation before dependent publication.</summary>
    [Theory]
    [MemberData(nameof(SourceDependencyLifetimes))]
    public async Task ReadAsync_DependentCurrentSource_RequiresTheActualOriginPageForItsEntireRead(
        string target,
        bool disposeOrigin
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: The measured nine-record origin/relation/dependent footprint now holds six text-key facts.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 15 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            cancellationToken);

        using var current = maintenance.OpenSource(source);
        using var origin = Assert.IsType<MySqlGraphWriteProtection.CurrentPage>(
            await current.ReadAsync(1, cancellationToken));

        await origin.EnsureNativeRelationAsync(cancellationToken);
        var relation = origin.NativeRelation;
        var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
        var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
        var equal = GraphRelationalProjection.Equal(
            GraphRelationalProjection.Property(row, key),
            GraphRelationalProjection.Property(parent, key));

        var participation = Expression.Lambda(
            MySqlGraphSourceQuery.Any(
                relation.Query,
                Expression.Lambda(equal, parent)),
            row);

        using var dependent = maintenance.OpenFeatureSource(
            source,
            MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
            participation,
            MySqlGraphNativeReadDependency.FromPoints(relation));

        if (disposeOrigin)
        {
            // WHY: The disposeOrigin theory branch intentionally revokes the originating scope before testing its
            // dependent replay.
            // ReSharper disable once DisposeOnUsingVariable
            origin.Dispose();
        }

        List<long> ids = [];

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var page = await dependent.ReadAsync(1, cancellationToken);

            if (page is not null)
            {
                for (var index = 0; index < page.Count; index++)
                {
                    ids.Add((long)page.Root.Value(page[index], key)!);
                }
            }
        });

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        dependent.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        origin.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure ?? new IOException("The dependent source control completed."),
            CancellationToken.None);

        // Assert
        if (disposeOrigin)
        {
            Assert.IsType<ObjectDisposedException>(failure);
            Assert.Empty(ids);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(s_expectedLong1L, ids);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Replays an auxiliary source's actual graph scope after its input converter changes.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadAsync_AuxiliaryCurrentSource_ReplaysItsActualProtectedMappedGraphScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new SourceScopeCodec();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, codec, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var key = source.Metadata.FindProperty(nameof(SourceControlWindow.StorageId))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "LOGICAL",
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        var capturedCalls = codec.Calls;
        codec.NativeScope = "BETA";
        using var features = new MySqlGraphFeatureSource(maintenance);
        using var current = features.Open(source);
        List<long> ids = [];

        // Act
        while (true)
        {
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is null)
            {
                break;
            }

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], key)!);
            }
        }

        var conversions = codec.Calls - capturedCalls;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("The auxiliary replay control completed."), CancellationToken.None);

        // Assert
        Assert.Equal(s_expectedLong11L, ids);
        Assert.Equal(0, conversions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Protects an auxiliary scope without parents while preserving disjoint graph writes.</summary>
    [Theory]
    [MemberData(nameof(CurrentPrimaryPopulations))]
    public async Task TryRequireSourceScope_AuxiliaryMappedScope_OwnsRealMetadataAndPreservesForeignGraphProgress(
        string target,
        bool includeAlphaParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent, cancellationToken);
        var actualParents = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA'",
            cancellationToken);

        var actualWindows = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `SourceControlWindows` WHERE `Tenant` = 'ALPHA'",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(competitor, "SET SESSION lock_wait_timeout = 1", cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        // Act
        var scope = maintenance.Protection.TryRequireSourceScope(source);
        var foreignRows = await competitor.Database.ExecuteSqlRawAsync(
            """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """,
            cancellationToken);

        var metadata = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "ALTER TABLE `SourceControlWindows` ADD COLUMN `ScopeProbe` int NULL",
            cancellationToken));

        Exception? sameScope = null;

        if (includeAlphaParent)
        {
            sameScope = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
                competitor,
                """
                UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
                WHERE `Tenant` = 'ALPHA' AND `StorageId` = 11
                """,
                cancellationToken));
        }

        var marker = boundary.HasQualifiedRollbackMarker;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("The auxiliary lock control completed."), CancellationToken.None);

        // Assert
        Assert.Equal(
            includeAlphaParent
                ? 1L
                : 0L,
            actualParents);

        Assert.Equal(
            includeAlphaParent
                ? 1L
                : 0L,
            actualWindows);

        Assert.NotNull(scope);
        Assert.Equal(1, foreignRows);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(metadata)
                .Number);

        if (includeAlphaParent)
        {
            Assert.Equal(
                1205,
                Assert.IsType<MySqlException>(sameScope)
                    .Number);
        }

        Assert.True(marker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Checks the bounded fresh maximum and strict suffix before changing physical-page generation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task BeginNativeScalarObservation_FreshNativeMaximumAndStrictSuffix_PreserveForeignParentProgress(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('ALPHA',20,1,2)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        _ = source.Metadata.FindProperty(nameof(SourceControlEdge.Id));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?> { [tenant] = "ALPHA" },
            cancellationToken);

        var helper = host.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(source.Metadata, helper);
        List<MySqlGraphParameter> parameters = [];
        var prefix = range
            .RequirePrefix(frame, source.Metadata)
            .Match(frame, table, parameters, "p");

        var mariaDb = MySqlTestSessionFacts.IsMariaDb(host);
        var maximumQuery = $$"""
            SELECT `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}})
            ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE
            """;

        var maximum = mariaDb
            ? "v_max"
            : $$"""({{maximumQuery}})""";

        var suffix = $$"""
            SELECT q.`Tenant`, q.`Id`
            FROM ((SELECT `p`.`Tenant`, `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}}) AND (`p`.`Tenant` > @guard0 OR (`p`.`Tenant` = @guard0 AND `p`.`Id` > 10)) AND
            (`p`.`Tenant` < @guard0 OR (`p`.`Tenant` = @guard0 AND `p`.`Id` < {{maximum}}))
            ORDER BY `p`.`Tenant`, `p`.`Id` LIMIT 64 FOR UPDATE)
            UNION ALL (SELECT `p`.`Tenant`, `p`.`Id`
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}}) AND `p`.`Id` = {{maximum}} AND `p`.`Id` > 10 FOR UPDATE)) AS q
            ORDER BY q.`Tenant`, q.`Id` LIMIT 64
            """;

        // WHY: MySQL has no anonymous BEGIN NOT ATOMIC block. Both actual SELECT results retain
        // native locking/current reads; scalar subqueries keep the maximum native without user variables.
        var statement = mariaDb
            ? $$"""
            BEGIN NOT ATOMIC DECLARE v_max BIGINT;
            SELECT `p`.`Id` INTO v_max
            FROM `SourceControlEdges` AS p FORCE INDEX (`PRIMARY`)
            WHERE ({{prefix}})
            ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE;
            SELECT v_max; {{suffix}}; END
            """
            : $$"""{{maximumQuery}}; {{suffix}}""";

        // Act
        using (frame.BeginNativeScalarObservation(cancellationToken))
        {
            var read = await MySqlGraphCommand.ReadProtectionAsync(
                frame.Lease,
                execution,
                statement,
                parameters,
                cancellationToken);

            Exception? failure = null;

            try
            {
                var native = read.NativeReader
                    ?? throw new InvalidOperationException("The scoped maximum probe has no original native reader.");

                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.Equal(20L, native.GetInt64(0));
                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.True(await native.NextResultAsync(cancellationToken));
                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.Equal("ALPHA", native.GetString(0));
                Assert.Equal(20L, native.GetInt64(1));
                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.False(await native.NextResultAsync(cancellationToken));
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup.DisposeAsync(boundary, read.Reader, failure);
            GraphReadCleanup.Throw(failure);
            frame.Validate(cancellationToken);
        }

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        var foreignWindow = await competitor.Database.ExecuteSqlRawAsync(
            """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """,
            cancellationToken);

        var foreignParent = await competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'BETA' AND `Id` = 10",
            cancellationToken);

        var sameScope = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'ALPHA' AND `Id` = 10",
            cancellationToken));

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            new IOException("The bounded scoped-page probe completed."),
            CancellationToken.None);

        // Assert
        Assert.Equal(1, foreignWindow);
        Assert.Equal(1, foreignParent);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(sameScope)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Qualifies the same current parent-read footprint with direct native commands and no Graph operation.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ExecuteNativeAsync_PlainNativeParentCursor_QualifiesOwnInsertFootprintAndRelease(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        var connection = (MySqlConnection)host.Database.GetDbConnection();
        var other = (MySqlConnection)competitor.Database.GetDbConnection();
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var hint = database.Target.IsMariaDb
            ? " FORCE INDEX (`PRIMARY`)"
            : " USE INDEX (`PRIMARY`)";

        const string columns = "`p`.`Tenant`, `p`.`Id`, `p`.`Tenant` AS __doka_raw0, `p`.`Id` AS __doka_raw1";
        var source = $$"""SELECT {{columns}} FROM `SourceControlEdges` AS p{{hint}} WHERE (`p`.`Tenant` = @guard0)""";

        List<(string Tenant, long Id)[]> maxima = [];
        List<bool> advances = [];
        List<(string Tenant, long Id)[]> batches = [];

        // Act
        await ExecuteNativeAsync(
            other,
            null,
            "SET SESSION innodb_lock_wait_timeout = 1",
            operationCancellationToken: cancellationToken);

        var isolation = await ScalarNativeAsync(
            connection,
            transaction,
            database.Target.IsMariaDb
                ? "SELECT @@tx_isolation"
                : "SELECT @@transaction_isolation",
            operationCancellationToken: cancellationToken);

        var guardRows = 0;

        await using (var command = ParentCommand(
            $$"""SELECT 1 FROM `SourceControlEdges`{{hint}} WHERE `Tenant` = @guard0 FOR UPDATE"""))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                guardRows++;
            }
        }

        var first = await MaximumAsync(null, operationCancellationToken: cancellationToken);
        batches.Add(await BoundedAsync(null, first[0], 1, operationCancellationToken: cancellationToken));
        await InsertNativeAsync(20, operationCancellationToken: cancellationToken);
        var second = await MaximumAsync(first[0], operationCancellationToken: cancellationToken);
        batches.Add(await BoundedAsync(first[0], second[0], 1, operationCancellationToken: cancellationToken));
        _ = await MaximumAsync(second[0], operationCancellationToken: cancellationToken);
        await InsertNativeAsync(30, operationCancellationToken: cancellationToken);
        var fresh = await MaximumAsync(null, operationCancellationToken: cancellationToken);
        batches.Add(await BoundedAsync(null, fresh[0], 64, operationCancellationToken: cancellationToken));
        var outsideOwnRows = await ScalarNativeAsync(
            other,
            null,
            "SELECT COUNT(*) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` IN (20,30)",
            operationCancellationToken: cancellationToken);

        const string windowUpdate = """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """;

        const string parentUpdate = """
            UPDATE `SourceControlEdges` SET `From` = 2
            WHERE `Tenant` = 'BETA' AND `Id` = 10
            """;

        var windowAttempt = await ObserveNativeUpdateAsync(windowUpdate, operationCancellationToken: cancellationToken);
        var parentAttempt = await ObserveNativeUpdateAsync(parentUpdate, operationCancellationToken: cancellationToken);
        await ExecuteNativeAsync(
            connection,
            transaction,
            "SAVEPOINT `native_parent_control_alive`",
            operationCancellationToken: cancellationToken);

        await ExecuteNativeAsync(
            connection,
            transaction,
            "RELEASE SAVEPOINT `native_parent_control_alive`",
            operationCancellationToken: cancellationToken);

        var activeConnection = transaction.Connection;
        await transaction.RollbackAsync(cancellationToken);
        var windowAfter =
            await ExecuteNativeAsync(other, null, windowUpdate, operationCancellationToken: cancellationToken);

        var parentAfter =
            await ExecuteNativeAsync(other, null, parentUpdate, operationCancellationToken: cancellationToken);

        _output.WriteLine(
            "Plain native parent control: "
            + JsonSerializer.Serialize(
                new
                {
                    Target = database.Target.Alias,
                    connection.ServerVersion,
                    Isolation = isolation,
                    Window = new
                    {
                        windowAttempt.Wait,
                        Error = (windowAttempt.Failure as MySqlException)?.Number,
                        BeforeRelease = windowAttempt.Affected,
                    },
                    Parent = new
                    {
                        parentAttempt.Wait,
                        Error = (parentAttempt.Failure as MySqlException)?.Number,
                        BeforeRelease = parentAttempt.Affected,
                    },
                    WindowAfterRelease = windowAfter,
                    ParentAfterRelease = parentAfter,
                }));

        // Assert
        Assert.Equal("REPEATABLE-READ", Assert.IsType<string>(isolation));
        Assert.Equal(0L, Convert.ToInt64(outsideOwnRows, CultureInfo.InvariantCulture));
        Assert.Same(connection, activeConnection);
        Assert.Equal(1, guardRows);
        Assert.Equal(
            s_expectedLong10L20L20L30L,
            maxima.Select(rows => Assert.Single(rows)
                .Id));

        Assert.Equal(s_expectedBoolTrueTrueFalseTrue, advances);
        Assert.Equal(
            s_expectedLong10L,
            batches[0]
                .Select(row => row.Id));

        Assert.Equal(
            s_expectedLong20L,
            batches[1]
                .Select(row => row.Id));

        Assert.Equal(
            s_expectedLong10L20L30L,
            batches[2]
                .Select(row => row.Id));

        Assert.All(
            maxima
                .Concat(batches)
                .SelectMany(rows => rows),
            row => Assert.Equal("ALPHA", row.Tenant));

        if (windowAttempt.Failure is null)
        {
            Assert.Null(windowAttempt.Wait);
            Assert.Equal(1, windowAttempt.Affected);
        }
        else
        {
            AssertForeignParentWait(windowAttempt.Affected, windowAttempt.Failure, windowAttempt.Wait, shared: true);
        }

        if (database.Target.IsMariaDb)
        {
            Assert.Null(windowAttempt.Failure);
            Assert.Null(parentAttempt.Failure);
            Assert.Null(parentAttempt.Wait);
            Assert.Equal(1, parentAttempt.Affected);
        }
        else
        {
            AssertForeignParentWait(parentAttempt.Affected, parentAttempt.Failure, parentAttempt.Wait, shared: false);
        }

        Assert.Equal(1, windowAfter);
        Assert.Equal(1, parentAfter);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(competitor.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);

        async Task<(int? Affected, Exception? Failure, WriterLockWaitObservation? Wait)>
            ObserveNativeUpdateAsync(
                string sql,
                CancellationToken operationCancellationToken
            )
        {
            await using var command = other.CreateCommand();
            command.CommandText = sql;
            var pending = command.ExecuteNonQueryAsync(operationCancellationToken);
            WriterLockWaitObservation? wait = null;
            int? affected = null;

            while (!pending.IsCompleted)
            {
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(

                    // WHY: Every call to this local observer is awaited before its captured native resources are
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    observer,
                    other.ServerThread,
                    connection.ServerThread,
                    operationCancellationToken);

                if (wait is not null)
                {
                    break;
                }
            }

            var failure = await Record.ExceptionAsync(async () =>
            {
                affected = await pending;
            });

            return (affected, failure, wait);
        }

        Task<int> InsertNativeAsync(
            long id,
            CancellationToken operationCancellationToken
        ) => ExecuteNativeAsync(
            connection,
            transaction,
            $$"""
            INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`)
            VALUES ('ALPHA',{{id.ToString(CultureInfo.InvariantCulture)}},1,2)
            """,
            operationCancellationToken: operationCancellationToken);

        async Task<int> ExecuteNativeAsync(
            MySqlConnection owner,
            MySqlTransaction? unit,
            string sql,
            CancellationToken operationCancellationToken
        )
        {
            await using var command = owner.CreateCommand();
            command.Transaction = unit;
            command.CommandText = sql;

            return await command.ExecuteNonQueryAsync(operationCancellationToken);
        }

        async Task<object?> ScalarNativeAsync(
            MySqlConnection owner,
            MySqlTransaction? unit,
            string sql,
            CancellationToken operationCancellationToken
        )
        {
            await using var command = owner.CreateCommand();
            command.Transaction = unit;
            command.CommandText = sql;

            return await command.ExecuteScalarAsync(operationCancellationToken);
        }

        MySqlCommand ParentCommand(
            string sql,
            (string Tenant, long Id)? after = null,
            (string Tenant, long Id)? upper = null
        )
        {
            var command = connection.CreateCommand();

            // WHY: The local command factory is consumed by awaited reads before the native transaction ends.
            // ReSharper disable once AccessToDisposedClosure
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.Add(new MySqlParameter("@guard0", MySqlDbType.VarChar) { Value = "ALPHA" });

            if (after is { } previous)
            {
                command.Parameters.Add(new MySqlParameter("@after1", MySqlDbType.VarChar) { Value = previous.Tenant });
                command.Parameters.Add(new MySqlParameter("@after2", MySqlDbType.Int64) { Value = previous.Id });
            }

            if (upper is { } last)
            {
                var start = after is null
                    ? "1"
                    : "3";

                var end = after is null
                    ? "2"
                    : "4";

                command.Parameters.Add(
                    new MySqlParameter($$"""@upper{{start}}""", MySqlDbType.VarChar)
                    {
                        Value = last.Tenant,
                    });

                command.Parameters.Add(
                    new MySqlParameter(
                        $$"""
                        @upper{{end}}
                        """,
                        MySqlDbType.Int64) { Value = last.Id });
            }

            return command;
        }

        async Task<(string Tenant, long Id)[]> MaximumAsync(
            (string Tenant, long Id)? after,
            CancellationToken operationCancellationToken
        )
        {
            var advance = after is null
                ? "TRUE"
                : """((`maximum`.`Tenant` > @after1) OR (`maximum`.`Tenant` = @after1 AND `maximum`.`Id` > @after2))""";

            var sql = $$"""
                SELECT `maximum`.*, (CASE WHEN {{advance}} THEN TRUE ELSE FALSE END) AS __doka_advance
                FROM ({{source}}
                ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE) AS `maximum`
                """;

            await using var command = ParentCommand(sql, after);
            await using var reader = await command.ExecuteReaderAsync(operationCancellationToken);
            List<(string Tenant, long Id)> rows = [];

            while (await reader.ReadAsync(operationCancellationToken))
            {
                rows.Add((reader.GetString(0), reader.GetInt64(1)));
                advances.Add(reader.GetBoolean(4));
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var result = rows.ToArray();
            maxima.Add(result);

            return result;
        }

        async Task<(string Tenant, long Id)[]> BoundedAsync(
            (string Tenant, long Id)? after,
            (string Tenant, long Id) upper,
            int maximum,
            CancellationToken operationCancellationToken
        )
        {
            var selected = $$"""
                {{source}}{{(after is null
                    ? string.Empty
                    : """ AND ((`p`.`Tenant` > @after1) OR (`p`.`Tenant` = @after1 AND `p`.`Id` > @after2))""")}}
                """;

            var tenant = after is null
                ? "@upper1"
                : "@upper3";

            var id = after is null
                ? "@upper2"
                : "@upper4";

            var limit = maximum.ToString(CultureInfo.InvariantCulture);
            var strict = $$"""
                {{selected}} AND ((`p`.`Tenant` < {{tenant}}) OR (`p`.`Tenant` = {{tenant}} AND `p`.`Id` <
                {{id}}))
                ORDER BY `p`.`Tenant`, `p`.`Id` LIMIT {{limit}} FOR UPDATE
                """;

            var point = $$"""{{selected}} AND (`p`.`Tenant` = {{tenant}} AND `p`.`Id` = {{id}}) FOR UPDATE""";
            var sql = $$"""
                SELECT `bounded`.*
                FROM (({{strict}})
                UNION ALL ({{point}})) AS `bounded`
                ORDER BY `bounded`.`Tenant`, `bounded`.`Id` LIMIT {{limit}}
                """;

            await using var command = ParentCommand(sql, after, upper);
            await using var reader = await command.ExecuteReaderAsync(operationCancellationToken);
            List<(string Tenant, long Id)> rows = [];

            while (await reader.ReadAsync(operationCancellationToken))
            {
                rows.Add((reader.GetString(0), reader.GetInt64(1)));
            }

            return rows.ToArray();
        }
    }

    /// <summary>
    /// Preserves bounded current reads and EOF while qualifying native foreign-parent lock footprints.
    /// </summary>
    [Theory]
    [MemberData(nameof(ScopedPhysicalPageCases))]
    public async Task OpenCursor_ScopedPhysicalPages_ObserveFreshBoundsAndPreserveForeignProgress(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, scenario is not "empty", cancellationToken);

        if (scenario is "empty")
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
                cancellationToken);
        }

        if (scenario is "short" or "batches" or "delete")
        {
            await InsertAsync(20, operationCancellationToken: cancellationToken);
        }

        if (scenario is "batches")
        {
            await InsertAsync(30, operationCancellationToken: cancellationToken);
            await InsertAsync(40, operationCancellationToken: cancellationToken);
            await InsertAsync(50, operationCancellationToken: cancellationToken);
        }

        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        var id = source.Metadata.FindProperty(nameof(SourceControlEdge.Id))!;
        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var observation = database.Probe.Observe();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?> { [tenant] = "ALPHA" },
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiterId = ((MySqlConnection)competitor.Database.GetDbConnection()).ServerThread;

        // Act
        using (var cursor = range.OpenCursor(locator))
        {
            switch (scenario)
            {
                case "empty":
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    var absent = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`) VALUES ('ALPHA',90,1,2)",
                        cancellationToken));

                    Assert.Equal(
                        1205,
                        Assert.IsType<MySqlException>(absent)
                            .Number);

                    await InsertAsync(10, operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    break;
                case "batches":
                    await ReadAsync(cursor, 2, [10, 20], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, [30, 40], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, [50], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    break;
                case "short":
                    await ReadAsync(cursor, 64, [10, 20], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 64, null, operationCancellationToken: cancellationToken);
                    break;
                default:
                    await ReadAsync(cursor, 1, [10], operationCancellationToken: cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertAsync(20, operationCancellationToken: cancellationToken);
                        await ReadAsync(cursor, 1, [20], operationCancellationToken: cancellationToken);
                    }
                    else if (scenario is "delete")
                    {
                        await MaintenanceFixture.ExecuteAsync(
                            host,
                            "DELETE FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` = 20",
                            cancellationToken);
                    }

                    await ReadAsync(cursor, 1, null, operationCancellationToken: cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertAsync(30, operationCancellationToken: cancellationToken);
                    }

                    var beforeTerminal = database.Probe.Commands.Count;
                    await ReadAsync(cursor, 1, null, operationCancellationToken: cancellationToken);
                    Assert.Equal(beforeTerminal, database.Probe.Commands.Count);
                    break;
            }
        }

        using (var fresh = range.OpenCursor(locator))
        {
            await ReadAsync(
                fresh,
                64,
                scenario switch
                {
                    "short" => [10, 20],
                    "batches" => [10, 20, 30, 40, 50],
                    "insert" => [10, 20, 30],
                    _ => [10],
                },
                operationCancellationToken: cancellationToken);
        }

        var maximumReads = database.Probe.Commands.Count(command =>
            command.Sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal));

        var payloadReads = database.Probe.Commands.Count(command =>
            command.Sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal));

        var expectedMaximum = scenario switch
        {
            "batches" => 5,
            "insert" => 4,
            "empty" => 2,
            _ => 3,
        };

        var expectedPayload = scenario switch
        {
            "batches" => 4,
            "insert" => 3,
            "empty" => 1,
            _ => 2,
        };

        const string windowUpdate = """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """;

        const string parentUpdate = """
            UPDATE `SourceControlEdges` SET `From` = 2
            WHERE `Tenant` = 'BETA' AND `Id` = 10
            """;

        var windowAttempt =
            await ObserveForeignUpdateAsync(windowUpdate, operationCancellationToken: cancellationToken);

        var parentAttempt =
            await ObserveForeignUpdateAsync(parentUpdate, operationCancellationToken: cancellationToken);

        var nativeInsertFootprint = !database.Target.IsMariaDb && scenario is "insert";
        int? windowAfter = null;
        int? parentAfter = null;
        var sameScope = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'ALPHA' AND `Id` = 10",
            cancellationToken));

        _output.WriteLine(
            $"Maximum reads: {maximumReads}; payload reads: {payloadReads}; "
            + $"peak retained records: {execution.PeakRetainedRecords}.");

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            new IOException("The scoped physical-page control completed."),
            CancellationToken.None);

        var ownedTransaction = host.Database.CurrentTransaction;

        if (nativeInsertFootprint)
        {
            // WHY: The independent native control proves this optimizer-selected footprint. Graph never ends
            // the Host transaction; this test explicitly releases it before verifying both foreign writes resume.
            await transaction.RollbackAsync(cancellationToken);
            windowAfter = await competitor.Database.ExecuteSqlRawAsync(windowUpdate, cancellationToken);
            parentAfter = await competitor.Database.ExecuteSqlRawAsync(parentUpdate, cancellationToken);
        }

        // Assert
        Assert.Equal(expectedMaximum, maximumReads);
        Assert.Equal(expectedPayload, payloadReads);
        Assert.Same(transaction, ownedTransaction);

        if (nativeInsertFootprint)
        {
            if (windowAttempt.Failure is null)
            {
                Assert.Null(windowAttempt.Wait);
                Assert.Equal(1, windowAttempt.Affected);
            }
            else
            {
                AssertForeignParentWait(
                    windowAttempt.Affected,
                    windowAttempt.Failure,
                    windowAttempt.Wait,
                    shared: true);
            }

            AssertForeignParentWait(parentAttempt.Affected, parentAttempt.Failure, parentAttempt.Wait, shared: false);
            Assert.Equal(1, windowAfter);
            Assert.Equal(1, parentAfter);
        }
        else
        {
            Assert.Null(windowAttempt.Failure);
            Assert.Null(parentAttempt.Failure);
            Assert.Null(windowAttempt.Wait);
            Assert.Null(parentAttempt.Wait);
            Assert.Equal(1, windowAttempt.Affected);
            Assert.Equal(1, parentAttempt.Affected);
        }

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(sameScope)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);

        Task InsertAsync(
            long value,
            CancellationToken operationCancellationToken
        ) => MaintenanceFixture.ExecuteAsync(
            host,
            $$"""
            INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`)
            VALUES ('ALPHA',{{value.ToString(CultureInfo.InvariantCulture)}},1,2)
            """,
            operationCancellationToken);

        async Task ReadAsync(
            MySqlGraphPhysicalSource.Cursor cursor,
            int maximum,
            IReadOnlyList<long>? expected,
            CancellationToken operationCancellationToken
        )
        {
            using var page = await cursor.ReadAsync(maximum, operationCancellationToken);

            if (expected is null)
            {
                Assert.Null(page);
            }
            else
            {
                Assert.NotNull(page);
                Assert.Equal(
                    expected,
                    Enumerable
                        .Range(0, page.Count)
                        .Select(ordinal => Assert.IsType<long>(page.Value(ordinal, id))));
            }
        }

        async Task<(int? Affected, Exception? Failure, WriterLockWaitObservation? Wait)>
            ObserveForeignUpdateAsync(
                string sql,
                CancellationToken operationCancellationToken
            )
        {
            // WHY: Every call to this local observer is awaited before its captured native resources are disposed.
            // ReSharper disable once AccessToDisposedClosure
            var pending = competitor.Database.ExecuteSqlRawAsync(sql, operationCancellationToken);
            WriterLockWaitObservation? wait = null;
            int? affected = null;

            while (!pending.IsCompleted)
            {
                // WHY: Every call to this local observer is awaited before its captured native resources are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(
                    observer,
                    waiterId,
                    holderId,
                    operationCancellationToken);

                if (wait is not null)
                {
                    break;
                }
            }

            var failure = await Record.ExceptionAsync(async () =>
            {
                affected = await pending;
            });

            _output.WriteLine(
                "Scoped physical foreign update: "
                + JsonSerializer.Serialize(
                    new
                    {
                        Target = target,
                        Scenario = scenario,
                        Sql = sql,
                        Wait = wait,
                        Error = (failure as MySqlException)?.Number,
                        Affected = affected,
                    }));

            if (failure is not null)
            {
                // WHY: Every call to this local observer is awaited before its captured native resources are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                foreach (var command in database.Probe.Commands.Where(command => command.Kind == "reader"
                    && command.Sql.Contains("SourceControl", StringComparison.Ordinal)
                    && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)))
                {
                    _output.WriteLine("Held scoped physical: " + command.Sql);
                    _output.WriteLine(
                        "Native arguments: "
                        + JsonSerializer.Serialize(command.Parameters));
                }
            }

            return (affected, failure, wait);
        }
    }

    /// <summary>Requires the exact native foreign-parent record conflict instead of accepting any timeout.</summary>
    private static void AssertForeignParentWait(
        int? affected,
        Exception? failure,
        WriterLockWaitObservation? wait,
        bool shared
    )
    {
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Null(affected);
        Assert.NotNull(wait);
        Assert.Equal("PRIMARY", wait.Requested.Index);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Contains("`SourceControlEdges`", wait.Requested.Table, StringComparison.Ordinal);
        Assert.Contains("`SourceControlEdges`", wait.Blocking.Table, StringComparison.Ordinal);

        if (shared)
        {
            Assert.Equal("S,REC_NOT_GAP", wait.Requested.Mode);
        }
        else
        {
            Assert.True(wait.Requested.Mode is "X" or "X,REC_NOT_GAP");
        }

        Assert.True(wait.Blocking.Mode is "X" or "X,REC_NOT_GAP");
        Assert.True(wait.Blocking.Data is null or "'BETA', 10");
    }

    /// <summary>Records the actual native record that blocks a foreign-scope indexed update.</summary>
    [Theory]
    [MemberData(nameof(AuxiliaryLockPaths))]
    public async Task InspectAsync_AuxiliaryScopeDiagnosticRecordsActualForeign_WaitIndex(
        string target,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 10",
            cancellationToken);

        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var kind = path is "parent-scope" or "parent-page" or "parent-suffix"
            ? GraphSourceKind.Edge
            : GraphSourceKind.Window;

        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind == kind);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiterId = ((MySqlConnection)competitor.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        using var observation = database.Probe.Observe();
        MySqlGraphWriteProtection.MaintenanceScope? maintenance = null;
        MySqlGraphPhysicalSource.Range? range = null;
        Task<int>? pending = null;
        WriterLockWaitObservation? wait = null;
        var completedBeforeRelease = false;
        var affected = 0;
        Exception? failure = null;

        // Act
        try
        {
            if (path is "maintenance")
            {
                maintenance = await MySqlGraphWriteProtection.InspectAsync(
                    frame,
                    binding,
                    "ALPHA",
                    MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
                    null,
                    cancellationToken);
            }
            else
            {
                var values = new Dictionary<IProperty, object?>
                {
                    [source.Metadata.FindProperty("Tenant")!] = "ALPHA",
                };

                if (path is "owner-point")
                {
                    values.Add(source.Metadata.FindProperty(nameof(SourceControlWindow.Edge))!, 10L);
                }

                range = await MySqlGraphPhysicalSource.AcquireAsync(frame, source.Metadata, values, cancellationToken);

                if (path is "parent-page" or "parent-suffix")
                {
                    using var cursor = range.OpenCursor(source.Metadata.FindPrimaryKey()!.Properties);

                    using (var first = await cursor.ReadAsync(1, cancellationToken))
                    {
                        Assert.NotNull(first);
                        Assert.Equal(1, first.Count);
                        Assert.Equal(10L, first.Value(0, source.Metadata.FindProperty(nameof(SourceControlEdge.Id))!));
                    }

                    if (path is "parent-page")
                    {
                        using var last = await cursor.ReadAsync(1, cancellationToken);
                        Assert.Null(last);
                    }
                    else
                    {
                        using var processing = frame.BeginNativeScalarObservation(cancellationToken);
                        var last = await MySqlGraphCommand.ReadProtectionAsync(
                            frame.Lease,
                            execution,
                            """
                            SELECT 1
                            FROM `SourceControlEdges` FORCE INDEX (`PRIMARY`)
                            WHERE `Tenant` = 'ALPHA' AND `Id` > 10
                            ORDER BY `Tenant`, `Id` LIMIT 1 FOR UPDATE
                            """,
                            [],
                            cancellationToken);

                        Exception? lastFailure = null;

                        try
                        {
                            var native = last.NativeReader
                                ?? throw new InvalidOperationException("The diagnostic has no native reader.");

                            Assert.False(await native.ReadAsync(cancellationToken));
                            Assert.False(await native.NextResultAsync(cancellationToken));
                        }
                        catch (Exception primary)
                        {
                            lastFailure = primary;
                        }

                        lastFailure = await MySqlGraphMutationCleanup.DisposeAsync(
                            boundary,
                            last.Reader,
                            lastFailure);

                        GraphReadCleanup.Throw(lastFailure);
                        frame.Validate(cancellationToken);
                    }
                }
            }

            foreach (var command in database.Probe.Commands.Where(command =>
                command.Sql.Contains("SourceControl", StringComparison.Ordinal)
                && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)))
            {
                _output.WriteLine("Held " + path + ": " + command.Sql);
                _output.WriteLine(
                    "Native arguments: "
                    + JsonSerializer.Serialize(
                        command.Parameters.Select(parameter => new
                        {
                            parameter.Name,
                            parameter.Value,
                        })));
            }

            pending = competitor.Database.ExecuteSqlRawAsync(
                """
                UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
                WHERE `Tenant` = 'BETA' AND `StorageId` = 22
                """,
                watchdog.Token);

            while (!pending.IsCompleted)
            {
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(observer, waiterId, holderId, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }

            completedBeforeRelease = pending.IsCompleted;
            _output.WriteLine("Native " + path + " wait: " + JsonSerializer.Serialize(wait));
        }
        catch (Exception primary)
        {
            failure = primary;
        }
        finally
        {
            failure = GraphReadCleanup.Capture(maintenance, failure);
            failure = GraphReadCleanup.Capture(range, failure);

            try
            {
                await frame.CompensateAsync(
                    failure ?? new IOException("Release the diagnostic holder."),
                    CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            failure = await GraphReadCleanup.CaptureAsync(frame, failure);

            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            if (pending is not null)
            {
                try
                {
                    affected = await pending;
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }
        }

        GraphReadCleanup.Throw(failure);

        // Assert
        Assert.Equal(wait is null, completedBeforeRelease);

        if (wait is not null)
        {
            Assert.Equal(holderId, wait.BlockingThreadId);
            Assert.Equal(waiterId, wait.WaitingThreadId);
            Assert.Equal("LOCK WAIT", wait.WaitingState);
            Assert.Contains("SourceControl", wait.Blocking.Table, StringComparison.Ordinal);
        }

        Assert.Equal(1, affected);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, observer.NativeOpenReaders);
    }

    private static async Task SeedAuxiliaryScopesAsync(
        NativeContext host,
        bool includeAlphaParent,
        CancellationToken cancellationToken
    )
    {
        // WHY: BETA keeps valid parents even when ALPHA is empty, so the foreign-scope
        // progress control updates a genuine row while all native constraints stay enabled.
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('BETA',1,1),('BETA',2,1)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('BETA',10,1,2)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """
            INSERT INTO `SourceControlWindows` (`Tenant`, `StorageId`, `Edge`, `Start`, `End`)
            VALUES ('BETA',22,10,'2026-01-01 00:00:00','2026-01-01 12:00:00')
            """,
            cancellationToken);

        if (!includeAlphaParent)
        {
            return;
        }

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('ALPHA',10,1,2)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """
            INSERT INTO `SourceControlWindows` (`Tenant`, `StorageId`, `Edge`, `Start`, `End`)
            VALUES ('ALPHA',11,10,'2026-01-01 00:00:00','2026-01-01 12:00:00')
            """,
            cancellationToken);
    }

    private static void ConfigureSourceControls(
        ModelBuilder model,
        SourceScopeCodec? codec,
        bool includeAuxiliary = false,
        bool physicalPointIdentity = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var instances = model
            .Entity<SourceControlInstance>()
            .ToTable("SourceControlInstances")
            .UseStorageEngine("InnoDB");

        instances.HasKey(row => row.Id);
        instances
            .Property(row => row.Id)
            .HasMaxLength(32)
            .IsRequired()
            .ValueGeneratedNever();

        var nodes = model
            .Entity<SourceControlNode>()
            .ToTable("SourceControlNodes")
            .UseStorageEngine("InnoDB");

        nodes.HasKey(row => new
        {
            row.Tenant,
            row.Id,
        });

        nodes
            .Property(row => row.Tenant)
            .HasMaxLength(32)
            .IsRequired();

        nodes
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (physicalPointIdentity)
        {
            nodes
                .Property<long>("Partition")
                .ValueGeneratedNever();

            nodes.HasKey("Partition", nameof(SourceControlNode.Id));
            nodes
                .Property(row => row.Tenant)
                .IsRequired();
        }

        var edges = model
            .Entity<SourceControlEdge>()
            .ToTable("SourceControlEdges")
            .UseStorageEngine("InnoDB");

        edges.HasKey(row => new
        {
            row.Tenant,
            row.Id,
        });

        edges
            .Property(row => row.Tenant)
            .HasMaxLength(32)
            .IsRequired();

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (includeAuxiliary)
        {
            var windows = model
                .Entity<SourceControlWindow>()
                .ToTable("SourceControlWindows")
                .UseStorageEngine("InnoDB");

            windows.HasKey(row => new
            {
                row.Tenant,
                row.StorageId,
            });

            windows
                .Property(row => row.Tenant)
                .HasMaxLength(32)
                .IsRequired();

            windows
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            if (codec is not null)
            {
                windows
                    .Property(row => row.Tenant)
                    .HasConversion(
                        new ValueConverter<string, string>(value => codec.Encode(value), value => value));
            }
        }

        if (codec is not null)
        {
            var converter = new ValueConverter<string, string>(value => codec.Encode(value), value => value);
            instances
                .Property(row => row.Id)
                .HasConversion(converter);

            nodes
                .Property(row => row.Tenant)
                .HasConversion(converter);

            edges
                .Property(row => row.Tenant)
                .HasConversion(converter);
        }

        model.HasGraph<SourceControlGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceControlInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<SourceControlNode>(source => source
                .HasGraphKey(row => row.Tenant)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<SourceControlEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.Tenant)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .HasEdgeKey(row => row.Id);

                if (includeAuxiliary)
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<SourceControlWindow>(window =>
                            window
                                .HasGraphKey(row => row.Tenant)
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)));
                }
            });
        });
    }

    /// <summary>A returned EF wrapper cannot turn unequal native structural coordinates into permission.</summary>
    [Theory]
    [MemberData(nameof(SyntheticLiteralResults))]
    public async Task MatchMappedAsync_NativeLiteralEquality_IgnoresASyntheticTrueWrapper(
        string target,
        bool mapped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var replacement = new SyntheticLiteralResult();
        await using var context = database.CreateContext(interceptor: replacement);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<LiteralGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var equal = mapped
            ? await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
                frame,
                node.Metadata.FindProperty(nameof(MaintenanceFixture.Node.Id))!.GetRelationalTypeMapping(),
                "utf8mb4_unicode_ci",
                "first",
                "second",
                cancellationToken)
            : await MySqlGraphNativeLiteralEquality.MatchAsync(
                frame,
                node.Key!,
                GraphSourceKey.Of(new LiteralNodeKey(4, "first")),
                cancellationToken);

        var nativeFalse = await MaintenanceFixture.ScalarAsync(context, "SELECT 3 <=> 4", cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.False(equal);
        Assert.Equal(0L, nativeFalse);
        Assert.NotNull(replacement.Reader);
        Assert.True(replacement.Reader.InnerDisposed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Raw literal reads bypass synthetic wrapper reads while preserving actual owner cleanup.</summary>
    [Theory]
    [MemberData(nameof(LiteralReaderFailures))]
    public async Task LocalAsync_NativeLiteralReader_BypassesWrapperReadsAndPreservesActualOwnerCleanup(
        string target,
        bool cleanupOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = new OperationCanceledException(
            "Actual canonical literal read failed.",
            new CancellationToken(canceled: true));

        var cleanup = new IOException("Actual canonical literal reader cleanup failed.");
        var fault = new AcquisitionReaderFault(
            "literal",
            cleanupOnly
                ? null
                : primary,
            cleanup,
            database.Target.IsMariaDb);

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<LiteralGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, LiteralNodeKey, Guid>(
            binding,
            Guid.NewGuid(),
            new EdgeInput<LiteralNodeKey>(new LiteralNodeKey(3, "first"), new LiteralNodeKey(3, "second")),
            default);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        fault.Armed = false;
        var retained = execution.RetainedRecords;
        var recorded = boundary.CleanupFailures.ToArray();
        var native = await MaintenanceFixture.ScalarAsync(context, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The injected fault was lost."),
            CancellationToken.None);

        // Assert
        Assert.Same(cleanup, failure);
        Assert.Empty(recorded);
        Assert.Equal(0, fault.Reader?.ReadCalls);
        Assert.True(fault.Reader?.InnerDisposed);
        Assert.Equal(0L, retained);
        Assert.Equal(1L, native);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Ordinary resolver literals must retain the same native case and accent comparison as mapped atoms.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ScalarAsync_UnicodeLiteralEndpointAliases_AreComparedByTheNativeResolver(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureUnicodeLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "SET collation_connection = 'utf8mb4_unicode_ci'",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
            VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<UnicodeLiteralGraph>()
            .InGraph(7L);

        var request = graph.CreateRequest(
            GraphStructuralOperation.ContainsNode,
            new UnicodeNodeKey("RESUME", "first"),
            default!,
            false);

        var identity = new MySqlGraphIdentityResolution<long, UnicodeNodeKey, Guid>(request);
        var source = request.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var root = identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "original");
        var from = identity.Endpoint(source.SourceKey!, row);
        var to = identity.Endpoint(source.TargetKey!, row);
        var query = MySqlGraphSourceQuery.Select<bool[]>(
            root,
            Expression.Lambda(
                Expression.NewArrayInit(typeof(bool), from.Exists, to.Exists),
                row));

        using var observation = database.Probe.Observe();

        // Act
        var native = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT (CONVERT(0x52C3A973756DC3A9 USING utf8mb4) <=> 'RESUME')",
            cancellationToken);

        var endpoints = await query.ToListAsync(cancellationToken);
        var inspection = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, native);
        Assert.Equal([true, true], Assert.Single(endpoints));
        Assert.True(inspection.IsValid);
        Assert.Equal(GraphValidationAreas.Structure, inspection.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Overlapping participation aliases keep the one actual endpoint principal.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ScalarAsync_OverlappingNodeAliases_PreserveOneActualNativeEndpointClaim(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAliasDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<AliasGraph>()
            .InGraph(7L);

        var query = AliasClaimQuery(context);

        using var observation = database.Probe.Observe();

        // Act
        var native = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'first'",
            cancellationToken);

        var exists = await graph.ContainsNodeAsync("first", cancellationToken);
        var claims = await query.ToListAsync(cancellationToken);
        var inspection = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, native);
        Assert.True(exists);
        Assert.Equal([1, 1], Assert.Single(claims));
        Assert.True(inspection.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Generated metadata retains the same real-alias physical identity and protected validation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToListAsync_CompiledModel_PreservesNativeAliasClaimsAndProtectedNodeIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAliasDatabaseAsync(target, cancellationToken);
        await using var ordinary = database.CreateContext();
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.MaintenanceIdentity.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var singleton = generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("The generated native model has no actual singleton property.");

        var model = singleton.GetValue(null) as IModel
            ?? throw new InvalidOperationException("The generated native model singleton has the wrong type.");

        await using var compiled = database.CreateContext(model: model);
        await compiled.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await compiled.Database.BeginTransactionAsync(cancellationToken);
        var graph = compiled
            .Graph<AliasGraph>()
            .InGraph(7L);

        using var observation = database.Probe.Observe();

        // Act
        var claims = await AliasClaimQuery(compiled)
            .ToListAsync(cancellationToken);

        var exists = await graph.ContainsNodeAsync("first", cancellationToken);
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal([1, 1], Assert.Single(claims));
        Assert.True(exists);
        Assert.True(report.IsValid);
        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static IQueryable<int[]> AliasClaimQuery(
        NativeContext context
    )
    {
        var request = context
            .Graph<AliasGraph>()
            .InGraph(7L)
            .CreateRequest(GraphStructuralOperation.ContainsNode, "first", null!, false);

        var identity = new MySqlGraphIdentityResolution<long, string, Guid>(request);
        var source = request.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var root = identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "original");
        var from = identity.Endpoint(source.SourceKey!, row);
        var to = identity.Endpoint(source.TargetKey!, row);

        return MySqlGraphSourceQuery.Select<int[]>(
            root,
            Expression.Lambda(
                Expression.NewArrayInit(typeof(int), from.Claims, to.Claims),
                row));
    }

    /// <summary>
    /// Isolated native CI aliases are ambiguous only when different physical principals share the scope.
    /// </summary>
    [Theory]
    [MemberData(nameof(IsolatedClaims))]
    public async Task ContainsNodeAsync_IsolatedCanonicalCollisions_UseTheSameNativePhysicalIdentityAsOrdinaryReads(
        string target,
        bool sameScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureCollisionGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, CONVERT(0x52C3A973756DC3A9 USING utf8mb4),
            1, 'ok')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `OtherNodes` (`Partition`, `StorageId`, `GraphId`, `Id`, `Enabled`)
            VALUES (5, UNHEX('22222222222222222222222222222222'), {{(sameScope
                ? "7"
                : "99")}}, 'RESUME', 1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<CollisionGraph>()
            .InGraph(7L);

        using var observation = database.Probe.Observe();

        // Act
        var ordinary = await Record.ExceptionAsync(async () =>
        {
            await graph.ContainsNodeAsync("RESUME", cancellationToken);
        });

        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        if (sameScope)
        {
            Assert.Equal(
                GraphQueryFailureReason.SourceIdentityConflict,
                Assert.IsType<GraphQueryException>(ordinary)
                    .Reason);

            Assert.False(report.IsValid);
            Assert.Contains(
                report.Findings,
                finding => finding.Code is GraphValidationCode.ReferenceIntegrity
                    && finding.Target is GraphIssueTarget<long, string, Guid>.Node);
        }
        else
        {
            Assert.Null(ordinary);
            Assert.True(report.IsValid);
        }

        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Authoritative identity conflicts are visible before any derived generation can hide them.</summary>
    [Theory]
    [MemberData(nameof(OriginalClaims))]
    public async Task
        ValidateOriginalClaimsAsync_UninitializedStructure_RejectsDistinctPhysicalOriginalsWithOneLogicalIdentity(
            string target,
            string mode,
            bool valid
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureOriginalClaims(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok'),
            (UNHEX('99999999999999999999999999999999'), 99, 'first', 1, 'ok')
            """,
            cancellationToken);

        var kind = mode is "reversed-undirected"
            ? "U"
            : "D";

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
            VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', '{{kind}}', 1)
            """,
            cancellationToken);

        if (mode is not "alias")
        {
            var second = mode switch
            {
                "disjoint" => "99, 'FIRST', 'first', 'D'",
                "reversed-undirected" => "7, 'SECOND', 'FIRST', 'U'",
                _ => "7, 'FIRST', 'SECOND', 'D'",
            };

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
                VALUES (UNHEX('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB'), {{second}}, 1)
                """,
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var named = mode is "named" or "alias" or "disjoint";
        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(NamedOriginalClaimGraph)
                : typeof(SimpleOriginalClaimGraph));

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ValidateOriginalClaimsAsync(
                context
                    .Graph<NamedOriginalClaimGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await ValidateOriginalClaimsAsync(
                context
                    .Graph<SimpleOriginalClaimGraph>()
                    .InGraph(7L),
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.Equal(valid, result.Valid);
        Assert.Equal(GraphValidationAreas.Structure, result.Areas);
        Assert.Equal(
            mode is "alias"
                ? 2
                : 1,
            binding.Descriptor.Sources.Count(source => source.Kind is GraphSourceKind.Edge));

        if (!valid)
        {
            Assert.Contains(GraphValidationCode.EdgeIdentity, result.Codes);
        }

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static async Task<(bool Valid, GraphValidationAreas Areas, GraphValidationCode[] Codes)>
        ValidateOriginalClaimsAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        return (report.IsValid, report.ValidatedAreas, report
            .Findings
            .Select(finding => finding.Code)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
    }

    private static void ConfigureOriginalClaims(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureLiteralStorage(model);

        if (mode is "named" or "alias" or "disjoint")
        {
            model.HasGraph<NamedOriginalClaimGraph>(graph => ConfigureOriginalClaims(graph, mode));
        }
        else
        {
            model.HasGraph<SimpleOriginalClaimGraph>(graph => ConfigureOriginalClaims(graph, mode));
        }
    }

    private static void ConfigureOriginalClaims<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string mode
    )
        where TGraph : GraphAccess
    {
        graph
            .IsMixed()
            .AllowSelfEdges();

        var named = typeof(TGraph) == typeof(NamedOriginalClaimGraph);

        if (named)
        {
            graph.IsMultigraph();
        }

        graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<MaintenanceFixture.Node>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.Edges<MaintenanceFixture.Original>(ConfigureSource);

        if (mode is "alias")
        {
            // WHY: The explicitly selected EF name creates a distinct graph source declaration
            // over the same actual metadata and PK; a copied second row would be a real conflict.
            graph.Edges<MaintenanceFixture.Original>(typeof(MaintenanceFixture.Original).FullName!, ConfigureSource);
        }

        void ConfigureSource(
            EdgeBuilder<MaintenanceFixture.Original> source
        )
        {
            source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind, "D", "U")
                .WhereSource(row => row.Enabled);

            if (named)
            {
                // WHY: An existing required Host column supplies the logical key independently
                // of StorageId. The native CI collation must identify 'first' and 'FIRST'.
                source.HasEdgeKey(row => row.From);
            }
        }
    }

    /// <summary>
    /// Metadata inquiry grants only a conditional real read requirement from the complete declared union.
    /// </summary>
    [Theory]
    [MemberData(nameof(SourceFootprints))]
    public async Task CollectSource_SourceInquiry_RequiresCompleteActualRootCoverageAndAStableOperationBasis(
        string target,
        string mode,
        bool qualified
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureFootprint(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var binding = GraphBinding.Create(context, typeof(FootprintGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        GraphSupport? support = null;
        using var observation = database.Probe.Observe();

        // Act
        var entities = GraphRelationalSourceDependencies.CollectSource(source);
        var failure = Record.Exception(() => support = MySqlGraphWriterSourceQuery.InspectShape(binding, source));

        // Assert
        if (qualified)
        {
            Assert.Null(failure);
            Assert.Equal(GraphSupportStatus.Conditional, support?.Status);
            Assert.Contains(
                support?.Requirements ?? [],
                requirement =>
                    requirement.Code == "ActualProtectedSourceReadRequired");
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(support);
        }

        if (mode is "covered-skip" or "missing-skip-join" or "union")
        {
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintTag));
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintLink));
        }

        if (mode is "covered-nav" or "missing-nav" or "clock" or "dependency-clock" or "union")
        {
            Assert.Contains(entities, entity => entity.ClrType == typeof(FootprintRule));
        }

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void ConfigureFootprint(
        ModelBuilder model,
        string mode
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<GraphHostDomainProtectionTests.Owner>()
            .ToTable("FootOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GraphHostDomainProtectionTests.Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintNode>()
            .ToTable("FootNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintRule>()
            .ToTable("FootRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintRule>()
            .HasOne<FootprintNode>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => row.NodeId);

        model
            .Entity<FootprintTag>()
            .ToTable("FootTags")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintTag>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintNode>()
            .HasMany(row => row.Tags)
            .WithMany()
            .UsingEntity<FootprintLink>(
                right => right
                    .HasOne<FootprintTag>()
                    .WithMany()
                    .HasForeignKey(row => row.TagId),
                left => left
                    .HasOne<FootprintNode>()
                    .WithMany()
                    .HasForeignKey(row => row.NodeId),
                link =>
                {
                    link
                        .ToTable("FootLinks")
                        .UseStorageEngine("InnoDB");

                    link.HasKey(row => new
                    {
                        row.DomainId,
                        row.NodeId,
                        row.TagId,
                    });
                });

        if (mode is "clock")
        {
            model
                .Entity<FootprintNode>()
                .HasQueryFilter(row => DateTime.UtcNow > DateTime.UnixEpoch);
        }

        if (mode is "dependency-clock")
        {
            model
                .Entity<FootprintRule>()
                .HasQueryFilter(row => DateTime.UtcNow > DateTime.UnixEpoch);
        }

        model.HasGraph<FootprintGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<GraphHostDomainProtectionTests.Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<FootprintNode>(source =>
            {
                source
                    .HasGraphKey(row => row.DomainId)
                    .HasNodeKey(row => row.Id);

                if (mode is "covered-skip" or "missing-skip-join")
                {
                    source.WhereSource(row => row.Tags.Any(tag => tag.Enabled));
                }
                else if (mode is "union")
                {
                    source.WhereSource(row => row.Rules.Any(rule => rule.Enabled)
                        && row.Tags.Any(tag => tag.Enabled));
                }
                else
                {
                    source.WhereSource(row => row.Rules.Any(rule => rule.Enabled));
                }
            });

            graph.HasHostReadProof<long>(
                "source-footprint",
                proof =>
                {
                    proof
                        .FromInstance<GraphHostDomainProtectionTests.Owner>()
                        .HostNodes<FootprintNode>();

                    if (mode is "covered-nav" or "clock" or "dependency-clock" or "union")
                    {
                        proof.Dependency<FootprintRule>(row => row.DomainId);
                    }

                    if (mode is "covered-skip" or "missing-skip-join")
                    {
                        proof.Dependency<FootprintTag>(row => row.DomainId);
                    }

                    if (mode is "covered-skip")
                    {
                        proof.Dependency<FootprintLink>(row => row.DomainId);
                    }
                });

            if (mode is "union")
            {
                graph.HasHostReadProof<long>(
                    "second-source-footprint",
                    proof =>
                        proof
                            .FromInstance<GraphHostDomainProtectionTests.Owner>()
                            .HostNodes<FootprintNode>()
                            .Dependency<FootprintTag>(row => row.DomainId)
                            .Dependency<FootprintLink>(row => row.DomainId));
            }
        });
    }

    private static void ConfigureCollisionGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var alternate = model
            .Entity<OtherNode>()
            .ToTable("OtherNodes")
            .UseStorageEngine("InnoDB");

        alternate.HasKey(row => new
        {
            row.Partition,
            row.StorageId,
        });

        alternate
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        alternate
            .Property(row => row.Partition)
            .ValueGeneratedNever();

        alternate
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model.HasGraph<CollisionGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.HostNodes<OtherNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private async Task<NativeDatabase> CreateAliasDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigureLiteralStorage(model);
                model.HasGraph<AliasGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .IsMultigraph();

                    graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
                    graph.Nodes<MaintenanceFixture.Node>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .WhereSource(row => row.Enabled));

                    graph.HostNodes<MaintenanceFixture.Node>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .WhereSource(row => row.Enabled));

                    graph.Edges<MaintenanceFixture.Original>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .HasEdgeKey(row => row.StorageId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
                VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1)
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void ConfigureUnicodeLiteralGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var key = GraphKey.Components(
            (UnicodeNodeKey value) => new
            {
                value.Family,
                value.Id,
            },
            parts => new UnicodeNodeKey(parts.Family, parts.Id));

        model.HasGraph<UnicodeLiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Family = "R\u00e9sum\u00e9",
                        row.Id,
                    })
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(
                    key,
                    row => new
                    {
                        Family = "RESUME",
                        Id = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Family = "RESUME",
                        Id = row.To,
                    })
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private static void ConfigureLiteralGraph(
        ModelBuilder model
    )
    {
        ConfigureLiteralStorage(model);
        var key = GraphKey.Components(
            (LiteralNodeKey value) => new
            {
                value.Family,
                value.Id,
            },
            parts => new LiteralNodeKey(parts.Family, parts.Id));

        model.HasGraph<LiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceFixture.Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        row.Id,
                    })
                .WhereSource(row => row.Enabled));

            graph.Edges<MaintenanceFixture.Original>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        Id = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Family = (byte)3,
                        Id = row.To,
                    })
                .HasEdgeKey(row => row.StorageId));
        });
    }

    private static void ConfigureLiteralStorage(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<MaintenanceFixture.Instance>()
            .ToTable("MaintGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<MaintenanceFixture.Instance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Node>()
            .ToTable("MaintNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<MaintenanceFixture.Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Node>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .ToTable("MaintOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.From)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.To)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<MaintenanceFixture.Original>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();
    }

    /// <summary>
    /// Constant exclusive output keeps existing-row and absent-scope barriers while disjoint scope writes proceed.
    /// </summary>
    [Theory]
    [MemberData(nameof(DrainProjections))]
    public async Task DrainNodeScopeAsync_Exclusive_DrainPreservesNativeBarriersAndChangesOnlyReturnedColumns(
        string target,
        bool wideReference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var projection = new DrainProjection(rewrite: false, indexHint: "FORCE INDEX");
        await using var context = database.CreateContext(interceptor: projection);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "UPDATE `MaintNodes` SET `Payload` = REPEAT('x', 262144) WHERE `GraphId` = 7",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(node.Metadata, context.GetService<ISqlGenerationHelper>());
        projection.WideColumns = string.Join(", ", table.Properties.Select(property => table.Column(property)));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        // Act
        await DrainNodeScopeAsync(frame, node, table, wideReference, cancellationToken);
        var update = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            UPDATE `MaintNodes` SET `Payload` = 'competing'
            WHERE `StorageId` = UNHEX('11111111111111111111111111111111')
            """,
            cancellationToken));

        var insertion = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('55555555555555555555555555555555'), 7, 'absent', 1, 'competing')
            """,
            cancellationToken));

        var disjoint = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "UPDATE `MaintNodes` SET `Payload` = 'disjoint' WHERE `GraphId` = 99",
            cancellationToken));

        var retained = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        var released = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            UPDATE `MaintNodes` SET `Payload` = 'released'
            WHERE `StorageId` = UNHEX('11111111111111111111111111111111')
            """,
            cancellationToken));

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(update)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(insertion)
                .Number);

        Assert.Null(disjoint);
        Assert.Null(released);
        Assert.Equal(
            wideReference
                ? table.Properties.Length
                : 1,
            projection.FieldCount);

        if (wideReference)
        {
            Assert.Contains("Payload", projection.FieldNames);
        }
        else
        {
            Assert.DoesNotContain("Payload", projection.FieldNames);
        }

        Assert.Equal(4, projection.RowsRead);
        Assert.Contains(" FORCE INDEX (", projection.Sql, StringComparison.Ordinal);
        Assert.EndsWith(" FOR UPDATE", projection.Sql, StringComparison.Ordinal);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async ValueTask DrainNodeScopeAsync(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        MySqlGraphMutationTable table,
        bool wide,
        CancellationToken cancellationToken
    )
    {
        var scope = new Dictionary<IProperty, object?>
        {
            [source.GraphKey!.Properties.Single()
                .Metadata] = 7L,
        };

        var index = await MySqlGraphNativeIndexQualification.QualifyIndexAsync(
            frame,
            table,
            scope.Keys.ToArray(),
            cancellationToken);

        MySqlGraphNativeProtectionRead? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead.OpenAsync(
                frame,
                table,
                wide
                    ? table.Properties
                    : null,
                scope,
                index,
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                frame.Execution.AcquireTransition();
                frame.Execution.Checkpoint(cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup.DisposeAsync(frame.Boundary, read, failure);
        GraphReadCleanup.Throw(failure);
        await (read ?? throw new InvalidOperationException("The authentic reference read was not created."))
            .CompleteAsync(cancellationToken);
    }

    /// <summary>Even a SELECT-only interceptor rewrite cannot substitute for a qualified protection producer.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task InspectAsync_Exclusive_DrainRejectsARewrittenProjectionBeforeNativeDispatch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var projection = new DrainProjection(
            rewrite: true,
            indexHint: database.Target.IsMariaDb
                ? "FORCE INDEX"
                : "USE INDEX");

        await using var context = database.CreateContext(interceptor: projection);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(node.Metadata, context.GetService<ISqlGenerationHelper>());
        projection.WideColumns = string.Join(", ", table.Properties.Select(property => table.Column(property)));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                cancellationToken);
        });

        var retained = execution.RetainedRecords;
        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The native projection rewrite was not rejected."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(projection.Rewritten);
        Assert.Equal(0, projection.FieldCount);
        Assert.Equal(0, projection.RowsRead);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Mapped text adds charset roundtrip predicates before the actual native equality.
    private static bool IsLiteralEquality(
        string sql
    ) => sql.StartsWith("SELECT (", StringComparison.Ordinal)
        && sql.Contains("@literal0", StringComparison.Ordinal)
        && sql.Contains("<=>", StringComparison.Ordinal);

    private static async Task InitializeAsync(
        NativeContext context,
        bool named,
        CancellationToken cancellationToken
    )
    {
        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
    }

    private static async Task<(bool BeforeValid, long Findings, bool AfterValid,
        bool HasNodeTarget, bool HasEdgeTarget)> RepairAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var before = await graph.ValidateAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var after = await graph.ValidateAsync(cancellationToken);

        return (before.IsValid, before.TotalFindingCount.Value
            ?? throw new InvalidOperationException("Completed native validation must report its actual finding count."),
            after.IsValid,
            before.Findings.Any(finding => finding.Target is GraphIssueTarget<long, string, TEdgeKey>.Node),
            before.Findings.Any(finding => finding.Target is GraphIssueTarget<long, string, TEdgeKey>.Edge));
    }

    private static async Task CorruptAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        bool named,
        string corruption,
        CancellationToken cancellationToken
    )
    {
        var arc = named
            ? "Maint_MultiArc"
            : "Maint_SimpleArc";

        if (corruption is "missing-arc")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""DELETE FROM `{{arc}}` WHERE `S0` = 7 AND `Generation` = 1 LIMIT 1""",
                cancellationToken);

            return;
        }

        if (corruption is "incomplete-coverage" or "missing-active")
        {
            // WHY: The native CHECK/FK correctly reject an incoherent active tuple. A real
            // recoverable state first withdraws the complete nullable active relationship.
            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                UPDATE `Maint_Scope` SET `ActiveGeneration` = NULL, `ActiveShape` = NULL, `ActiveProof` =
                NULL
                WHERE `S0` = 7
                """,
                cancellationToken);

            if (corruption is "incomplete-coverage")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    "UPDATE `Maint_Generation` SET `CoverageValidated` = 0 WHERE `S0` = 7 AND `Generation` = 1",
                    cancellationToken);
            }

            return;
        }

        if (corruption is "withdrawn-isolate")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `MaintNodes` SET `Enabled` = 0 WHERE `GraphId` = 7 AND `Id` = 'lonely'",
                cancellationToken);

            return;
        }

        if (corruption is "zero-isolate")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `Maint_CompactNode` SET `Node` = 0 WHERE `S0` = 7 AND `Generation` = 1 AND `N0` = 'lonely'",
                cancellationToken);

            return;
        }

        if (corruption is "missing-original-map")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""DELETE FROM `{{arc}}` WHERE `S0` = 7 AND `Generation` = 1""",
                cancellationToken);

            if (named)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    "DELETE FROM `Maint_MultiOwner` WHERE `S0` = 7 AND `Generation` = 1",
                    cancellationToken);
            }

            await MaintenanceFixture.ExecuteAsync(
                context,
                "DELETE FROM `Maint_CompactOriginal` WHERE `S0` = 7 AND `Generation` = 1 LIMIT 1",
                cancellationToken);

            return;
        }

        var tableRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var role = descriptor.Adjacency!.Tables.Single(table => table.Role == tableRole);
        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The actual installed arc role is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var directed = corruption is "coherent-directed";
        var compact = descriptor
            .Adjacency
            .Tables
            .Any(adjacencyTable => adjacencyTable.Role is GraphAdjacencyTableRole.CompactNode);

        var originalHex = directed
            ? "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
            : "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

        string originalPredicate;

        if (named)
        {
            originalPredicate = $$"""`arc`.`L0` = UNHEX('{{originalHex}}')""";
        }
        else
        {
            var original = descriptor.Adjacency.Originals.Single();
            var position = original
                .ScopedPrincipalTuple
                .Select((property, index) => (property, index))
                .Single(item => item.property.Name == nameof(MaintenanceFixture.Original.StorageId))
                .index;

            var witness = original.WitnessTuple[position].Metadata;

            if (descriptor.Adjacency.Tables.Any(candidate => candidate.Role is GraphAdjacencyTableRole.CompactOriginal))
            {
                var mapRole = descriptor.Adjacency.Tables.Single(candidate =>
                    candidate.Role is GraphAdjacencyTableRole.CompactOriginal);

                var mapMetadata = context.Model.FindEntityType(mapRole.EntityName)
                    ?? throw new InvalidOperationException("The original-map role is absent.");

                var map = new MySqlGraphMutationTable(mapMetadata, context.GetService<ISqlGenerationHelper>());
                originalPredicate = $$"""
                    `arc`.`Original` = (SELECT `Original`
                    FROM {{map.Address}}
                    WHERE `S0` = 7 AND `Generation` = 1 AND {{map.Column(witness)}} = UNHEX('{{originalHex}}'))
                    """;
            }
            else
            {
                originalPredicate = $$"""{{table.Column(witness, "arc")}} = UNHEX('{{originalHex}}')""";
            }
        }

        const GraphAdjacencyEndpointSide side = GraphAdjacencyEndpointSide.To;
        await RewriteAsync(side, 0, operationCancellationToken: cancellationToken);

        if (!directed)
        {
            await RewriteAsync(GraphAdjacencyEndpointSide.From, 1, operationCancellationToken: cancellationToken);
        }

        async Task RewriteAsync(
            GraphAdjacencyEndpointSide endpointSide,
            int orientation,
            CancellationToken operationCancellationToken
        )
        {
            List<string> values = [];

            if (compact)
            {
                values.Add(
                    $$"""
                    {{table.Column(
                        table.Property(
                            endpointSide is GraphAdjacencyEndpointSide.From
                                ? "FromNode"
                                : "ToNode"),
                        "arc")}} = (SELECT `Node`
                    FROM `Maint_CompactNode`
                    WHERE `S0` = 7 AND `Generation` = 1 AND `N0` = 'lonely')
                    """);
            }
            else
            {
                var endpoint = descriptor.Adjacency.Endpoints.First(candidate => candidate.Side == endpointSide);
                var assigned = new HashSet<IProperty>();

                for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
                {
                    var destination = endpoint.WitnessTuple[index].Metadata;
                    var source = endpoint.PrincipalTuple[index].Metadata;
                    values.Add(
                        $$"""
                        {{table.Column(destination, "arc")}} =
                        `node`.`{{source.GetColumnName(StoreObjectIdentifier.Table("MaintNodes"))}}`
                        """);

                    assigned.Add(destination);
                }

                // WHY: Deduplicate canonical destinations against the same assigned set used by the preceding tuple
                // phase.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < endpoint.CanonicalEqualityTuple.Count; index++)
                {
                    var destination = endpoint.CanonicalEqualityTuple[index].Metadata;

                    if (assigned.Add(destination))
                    {
                        values.Add($$"""{{table.Column(destination, "arc")}} = `node`.`Id`""");
                    }
                }
            }

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                UPDATE {{table.Address}} AS `arc` CROSS JOIN `MaintNodes` AS `node` SET
                {{string.Join(", ", values)}}
                WHERE `node`.`GraphId` = 7 AND `node`.`Id` = 'lonely' AND `arc`.`S0` = 7 AND
                `arc`.`Generation` = 1 AND {{originalPredicate}} AND `arc`.`Orientation` =
                {{orientation.ToString(CultureInfo.InvariantCulture)}} AND `arc`.`Kind` = {{((byte)(directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected)).ToString(CultureInfo.InvariantCulture)}}
                """,
                operationCancellationToken);
        }
    }

    private sealed record ProtectedOriginalOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    /// <summary>Suppresses one real selected derived DML command while reporting a fabricated affected count.</summary>
    private sealed class SuppressedDerivedWrite : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool Invoked { get; private set; }
        internal string Prefix { get; set; } = "unarmed";

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && !Invoked
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Invoked = true;

                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Provides a scoped auxiliary source with a complete physical locator and declared owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlWindow
    {
        /// <summary>Gets or sets the complete graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the physical row identifier within its scope.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the declared original owner.</summary>
        public long Edge { get; set; }

        /// <summary>Gets or sets the inclusive stored UTC bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive stored UTC bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Provides actual mapped graph instances for the normal string-scope contract.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlInstance
    {
        /// <summary>Gets or sets the complete graph instance identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Provides a physical UTF8 scope shared by the graph and point roles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlNode
    {
        /// <summary>Gets or sets the graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets ordinary source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Provides a separate real InnoDB root for metadata-only source tests.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlEdge
    {
        /// <summary>Gets or sets the graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target identity.</summary>
        public long To { get; set; }
    }

    /// <summary>Declares only the actual source roles used by these native controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlGraph : GraphAccess<string, long, long>;

    private sealed class SourceScopeCodec
    {
        internal string NativeScope { get; set; } = "ALPHA";
        internal int Calls { get; private set; }

        internal string Encode(
            string value
        )
        {
            Calls++;

            return value is "LOGICAL"
                ? NativeScope
                : value;
        }
    }

    /// <summary>Separates logical named identity from the physical primary key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedOriginalClaimGraph : GraphAccess<long, string, string>;

    /// <summary>Uses complete endpoint/kind simple identities over native Unicode strings.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleOriginalClaimGraph : GraphAccess<long, string>;

    /// <summary>Supplies a source with independent one-to-many and skip-navigation read dependencies.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintNode
    {
        /// <summary>Gets or sets the complete physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets the actual one-to-many participation dependency.</summary>
        public List<FootprintRule> Rules { get; } = [];

        /// <summary>Gets the actual skip-navigation participation dependency.</summary>
        public List<FootprintTag> Tags { get; } = [];
    }

    /// <summary>Supplies a declared ordinary navigation dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintRule
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain advanced by a Host writer.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the related source node.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the target of an actual EF skip navigation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintTag
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain advanced by a Host writer.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the actual mapped join entity whose writes change skip-navigation membership.</summary>
    public sealed class FootprintLink
    {
        /// <summary>Gets or sets the full Host dependency domain.</summary>
        public long DomainId { get; init; }

        /// <summary>Gets or sets the source principal.</summary>
        public long NodeId { get; init; }

        /// <summary>Gets or sets the target principal.</summary>
        public long TagId { get; init; }
    }

    /// <summary>Uses the exact source footprint without adding a second property or predicate compiler.</summary>
    public sealed class FootprintGraph : GraphAccess<long, long>;

    /// <summary>Uses a separate physical composite principal with the same canonical Unicode node domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OtherNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction during the scalar-only operations.</summary>
        public OtherNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the first complete physical locator coordinate.</summary>
        public int Partition { get; set; }

        /// <summary>Gets or sets the second complete physical locator coordinate.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the graph-instance scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native Unicode node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Uses two physically separate node sources to expose isolated canonical collisions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CollisionGraph : GraphAccess<long, string, Guid>;

    /// <summary>Uses two real participation aliases of one physical node for native principal comparison.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<long, string, Guid>;

    /// <summary>Uses a virtual Unicode family coordinate with native case/accent comparison.</summary>
    /// <param name="Family">The native family value.</param>
    /// <param name="Id">The mapped node identity.</param>
    public readonly record struct UnicodeNodeKey(
        string Family,
        string Id
    );

    /// <summary>Uses Unicode virtual families without an artificial Host family column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnicodeLiteralGraph : GraphAccess<long, UnicodeNodeKey, Guid>;

    /// <summary>Uses a virtual family coordinate without inventing a physical Host column.</summary>
    /// <param name="Family">The canonical family discriminator.</param>
    /// <param name="Id">The mapped native identity within the family.</param>
    public readonly record struct LiteralNodeKey(
        byte Family,
        string Id
    );

    /// <summary>Maps one literal family through the actual named-edge local acquisition.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGraph : GraphAccess<long, LiteralNodeKey, Guid>;

    /// <summary>Observes authentic fixed projections or attempts one explicitly tested invalid rewrite.</summary>
    private sealed class DrainProjection : DbCommandInterceptor
    {
        private readonly string _indexHint;
        private readonly bool _rewrite;

        public DrainProjection(
            bool rewrite,
            string indexHint
        )
        {
            _rewrite = rewrite;
            _indexHint = indexHint;
        }

        internal string WideColumns { get; set; } = string.Empty;
        internal string Sql { get; private set; } = string.Empty;
        internal int FieldCount { get; private set; }
        internal string[] FieldNames { get; private set; } = [];
        internal int RowsRead { get; private set; }
        internal bool Rewritten { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains(
                    $$"""
                     FROM `MaintNodes` {{_indexHint}} (
                    """,
                    StringComparison.Ordinal)
                && command.CommandText.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                if (_rewrite)
                {
                    command.CommandText = $$"""SELECT {{WideColumns}}{{command.CommandText[8..]}}""";
                    Rewritten = true;
                }

                Sql = command.CommandText;
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == Sql)
            {
                FieldCount = result.FieldCount;
                FieldNames = new string[result.FieldCount];

                for (var index = 0; index < FieldNames.Length; index++)
                {
                    FieldNames[index] = result.GetName(index);
                }

                return ValueTask.FromResult<DbDataReader>(new MaintenanceReader(result, onRow: () => RowsRead++));
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Wraps exactly one productive native acquisition reader after its command executes.</summary>
    private sealed class AcquisitionReaderFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly bool _isMariaDb;
        private readonly Exception? _readFailure;
        private readonly string _stage;

        private bool _headerRead;

        public AcquisitionReaderFault(
            string stage,
            Exception? readFailure,
            Exception cleanupFailure,
            bool isMariaDb
        )
        {
            _stage = stage;
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _isMariaDb = isMariaDb;
        }

        internal bool Armed { get; set; }
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var sql = command.CommandText;

            if (Armed
                && sql.Contains("FROM `Maint_Scope` WHERE", StringComparison.Ordinal)
                && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                _headerRead = true;
            }

            var match = _stage switch
            {
                "drain" => sql.StartsWith(
                        $$"""
                        SELECT 1 FROM `MaintNodes` {{(_isMariaDb
                            ? "FORCE INDEX"
                            : "USE INDEX")}} (
                        """,
                        StringComparison.Ordinal)
                    && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
                "header-unique" => _headerRead
                    && sql.Contains("information_schema.STATISTICS", StringComparison.Ordinal)
                    && command
                        .Parameters
                        .Cast<DbParameter>()
                        .Any(parameter => parameter.Value is "Maint_Scope"),
                "header-row" => sql.Contains("FROM `Maint_Scope` WHERE", StringComparison.Ordinal)
                    && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
                "generations" => sql.StartsWith("SELECT `Generation`, `ShapeFormat`", StringComparison.Ordinal),
                "same-physical" => sql.StartsWith("SELECT 1 FROM `MaintNodes` WHERE", StringComparison.Ordinal),

                // WHY: Raw SQL can wrap between CROSS and JOIN; match both node aliases so layout cannot skip
                // the intended reader failure injection.
                "same-node" => sql.Contains("FROM `MaintNodes` AS `first`", StringComparison.Ordinal)
                    && sql.Contains("JOIN `MaintNodes` AS `second`", StringComparison.Ordinal),
                "literal" => IsLiteralEquality(sql),
                _ => false,
            };

            if (Armed
                && Reader is null
                && match)
            {
                Reader = new MaintenanceReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class SyntheticIndexColumns : DbCommandInterceptor
    {
        internal Dictionary<string, string[]> Expected { get; } = new(StringComparer.Ordinal);
        internal bool Armed { get; set; }
        internal bool Applied { get; private set; }
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("information_schema.STATISTICS", StringComparison.Ordinal)
                || command
                    .Parameters
                    .Cast<DbParameter>()
                    .All(parameter => !(parameter.Value is "MaintNodes")))
            {
                return ValueTask.FromResult(result);
            }

            var columns = command
                .Parameters
                .Cast<DbParameter>()
                .FirstOrDefault(parameter =>
                    parameter.Value is string name && Expected.ContainsKey(name))
                ?.Value is string index
                ? Expected[index]
                : [];

            var row = -1;
            Applied = true;
            Reader = new MaintenanceReader(
                result,
                onRow: () => row++,
                strings: ordinal =>
                    result
                        .GetName(ordinal)
                        .Equals("COLUMN_NAME", StringComparison.OrdinalIgnoreCase)
                    && (uint)row < (uint)columns.Length
                        ? columns[row]
                        : result.GetString(ordinal));

            return ValueTask.FromResult<DbDataReader>(Reader);
        }
    }

    private sealed class SyntheticLiteralResult : DbCommandInterceptor
    {
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsLiteralEquality(command.CommandText))
            {
                Reader = new MaintenanceReader(result, boolean: true);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class SyntheticStructureResult : DbCommandInterceptor
    {
        private readonly bool _forge;

        public SyntheticStructureResult(
            bool forge
        )
        {
            _forge = forge;
        }

        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("(SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains("`SourceControlEdges`", StringComparison.Ordinal)
                && command.CommandText.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal))
            {
                Assert.Equal(4, result.FieldCount);
                Reader = new MaintenanceReader(
                    result,
                    booleans: ordinal => (!_forge || ordinal != 1) && result.GetBoolean(ordinal));

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Releases a real native reader before exposing an independent cleanup failure.</summary>
    private sealed class MaintenanceReader : ForwardingDbDataReader
    {
        private readonly bool? _boolean;
        private readonly Func<int, bool>? _booleans;
        private readonly Exception? _cleanupFailure;
        private readonly Action? _onRow;
        private readonly Exception? _readFailure;
        private readonly Func<int, string>? _strings;

        public MaintenanceReader(
            DbDataReader inner,
            Exception? readFailure = null,
            Exception? cleanupFailure = null,
            Action? onRow = null,
            bool? boolean = null,
            Func<int, string>? strings = null,
            Func<int, bool>? booleans = null
        )
            : base(inner)
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _onRow = onRow;
            _boolean = boolean;
            _strings = strings;
            _booleans = booleans;
        }

        internal bool InnerDisposed { get; private set; }
        internal int ReadCalls { get; private set; }

        /// <inheritdoc />
        public override int Depth => Inner.Depth;

        /// <inheritdoc />
        public override int FieldCount => Inner.FieldCount;

        /// <inheritdoc />
        public override bool HasRows => Inner.HasRows;

        /// <inheritdoc />
        public override bool IsClosed => Inner.IsClosed;

        /// <inheritdoc />
        public override int RecordsAffected => Inner.RecordsAffected;

        /// <inheritdoc />
        public override object this[
            int ordinal
        ] => Inner[ordinal];

        /// <inheritdoc />
        public override object this[
            string name
        ] => Inner[name];

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        ) => _booleans?.Invoke(ordinal) ?? _boolean ?? Inner.GetBoolean(ordinal);

        /// <inheritdoc />
        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        /// <inheritdoc />
        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        /// <inheritdoc />
        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        /// <inheritdoc />
        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        /// <inheritdoc />
        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        /// <inheritdoc />
        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        /// <inheritdoc />
        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        /// <inheritdoc />
        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        /// <inheritdoc />
        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        /// <inheritdoc />
        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        /// <inheritdoc />
        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        /// <inheritdoc />
        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        /// <inheritdoc />
        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        /// <inheritdoc />
        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        /// <inheritdoc />
        public override string GetString(
            int ordinal
        ) => _strings?.Invoke(ordinal) ?? Inner.GetString(ordinal);

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        /// <inheritdoc />
        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        /// <inheritdoc />
        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        /// <inheritdoc />
        public override bool NextResult() => Inner.NextResult();

        /// <inheritdoc />
        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => Inner.NextResultAsync(cancellationToken);

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read()
        {
            ReadCalls++;

            if (_readFailure is not null)
            {
                throw _readFailure;
            }

            var present = Inner.Read();

            if (present)
            {
                _onRow?.Invoke();
            }

            return present;
        }

        /// <inheritdoc />
        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ReadCalls++;

            if (_readFailure is not null)
            {
                throw _readFailure;
            }

            var present = await Inner.ReadAsync(cancellationToken);

            if (present)
            {
                _onRow?.Invoke();
            }

            return present;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            // WHY: The cleanup failure must be real to the consumer without leaking the actual
            // server reader. Subsequent native commands independently verify it has been released.
            await Inner.DisposeAsync();
            InnerDisposed = true;

            if (_cleanupFailure is not null)
            {
                throw _cleanupFailure;
            }
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                Inner.Dispose();
                InnerDisposed = true;

                if (_cleanupFailure is not null)
                {
                    throw _cleanupFailure;
                }
            }
        }
    }

    private sealed class TargetInterference : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool Invoked { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.StartsWith("UPDATE `Maint_Scope`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`ActiveGeneration`", StringComparison.Ordinal))
            {
                return result;
            }

            Armed = false;
            Invoked = true;
            await using var interference = command.Connection?.CreateCommand()
                ?? throw new InvalidOperationException("The actual native publication connection is absent.");

            interference.Transaction = command.Transaction;
            interference.CommandText = """
            UPDATE `Maint_Scope` SET `TargetGeneration` = NULL, `TargetShape` = NULL
            WHERE `S0` = 7
            """;

            await interference.ExecuteNonQueryAsync(cancellationToken);

            return result;
        }
    }
}
