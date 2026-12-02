namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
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
}
