namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    /// <summary>Runs every selected pinned target with its actual default and both explicit session settings.</summary>
    public static TheoryData<string, string> SessionProfiles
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
                cases.Add(target.Alias, "Default");
                cases.Add(target.Alias, "Off");
                cases.Add(target.Alias, "On");
            }

            return cases;
        }
    }

    /// <summary>Keeps the independent share and update controls as separately executed cases.</summary>
    public static TheoryData<string, string, bool> PhysicalLocks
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
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Executes the mapped candidate and independent native derived control on separate old views.</summary>
    public static TheoryData<string, string, bool, bool> DerivedControls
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
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    foreach (var update in new[] { false, true })
                    {
                        cases.Add(target.Alias, profile, update, false);
                        cases.Add(target.Alias, profile, update, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises both directions of each independently mutable flat participation predicate.</summary>
    public static TheoryData<string, string, string, bool> PredicateChanges
    {
        get
        {
            var cases = new TheoryData<string, string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    foreach (var property in new[] { "Enabled", "Deleted", "Tenant" })
                    {
                        cases.Add(target.Alias, profile, property, false);
                        cases.Add(target.Alias, profile, property, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Keeps selectively disabled named filters separate from the remaining active host filter.</summary>
    public static TheoryData<string, string, string> NamedFilterCases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    cases.Add(target.Alias, profile, "Tenant");
                    cases.Add(target.Alias, profile, "SoftDelete");
                }
            }

            return cases;
        }
    }

    /// <summary>Runs the ordinary, mapped and direct controls against each distinct incarnation boundary.</summary>
    public static TheoryData<string, string, string, string> IncarnationReads
    {
        get
        {
            var cases = new TheoryData<string, string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    foreach (var change in new[] { "deleted", "new", "unchanged", "own" })
                    {
                        foreach (var read in new[] { "ordinary", "mapped", "native" })
                        {
                            cases.Add(target.Alias, profile, change, read);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates the pure physical key lock from an EF-filtered mapped key semijoin.</summary>
    public static TheoryData<string, string, bool> KeyReadControls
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
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Changes only rule eligibility, using each actual EF predicate topology.</summary>
    public static TheoryData<string, string, WriterReadFilterProfile, bool> RuleDependencies
    {
        get
        {
            var cases = new TheoryData<string, string, WriterReadFilterProfile, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    foreach (var filter in new[]
                        {
                            WriterReadFilterProfile.Flat,
                            WriterReadFilterProfile.GlobalRules,
                            WriterReadFilterProfile.NavigationRules,
                        })
                    {
                        cases.Add(target.Alias, profile, filter, false);
                        cases.Add(target.Alias, profile, filter, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates both changed-rule directions in the explicitly locked native control.</summary>
    public static TheoryData<string, string, bool> NativeRuleDirections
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
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Reuses both actual mapped root kinds across successive completed executions.</summary>
    public static TheoryData<string, string, bool> RootKinds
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
                foreach (var profile in new[] { "Default", "Off", "On" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    private static async Task<WriterReadRow[]> ReadCompiledRowsAsync(
        IAsyncEnumerable<WriterReadRow> rows,
        CancellationToken cancellationToken
    )
    {
        List<WriterReadRow> values = [];

        await foreach (var row in rows.WithCancellation(cancellationToken))
        {
            values.Add(row);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static async Task<int> CommitRuleChangeAsync(
        WriterReadBasisFixture fixture,
        long ruleId,
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        await using var writer = fixture.CreateContext();
        await using var transaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var changed = await writer
            .Rules
            .Where(row => row.StorageId == ruleId)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Enabled, enabled)
                    .SetProperty(row => row.Version, 2L)
                    .SetProperty(row => row.Payload, "rule-after"),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return changed;
    }

    private static WriterReadRow BeforeRow() => new(
        101,
        7,
        new Guid("11111111-1111-1111-1111-111111111111"),
        1,
        true,
        false,
        1,
        "before");

    private static WriterReadRow AfterRow() => new(
        101,
        7,
        new Guid("11111111-1111-1111-1111-111111111111"),
        1,
        true,
        false,
        2,
        "after");

    private static IQueryable<WriterReadRow> EnabledPrimaryOrdinaryNodes(
        WriterReadBasisContext host
    ) => WriterReadBasisFixture.ProjectNodes(
        WriterReadBasisFixture
            .OrdinaryRoot(host, 7, WriterReadBasisFixture.PrimaryNodeId)
            .Where(row => row.Enabled));

    private static void AssertAppliedSnapshotProfile(
        WriterOwnedSessionProfile owned,
        string profile
    ) => Assert.Equal(
        profile == "Default"
            ? owned.Original.SnapshotIsolation
            : owned.Original.IsMariaDb && profile == "On",
        owned.Applied.SnapshotIsolation);

    private static void AssertSessionIdentityRetained(
        WriterSessionFacts beforeFacts,
        WriterSessionFacts afterFacts
    )
    {
        Assert.Equal(beforeFacts.Autocommit, afterFacts.Autocommit);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(beforeFacts.OptimizerSwitch, afterFacts.OptimizerSwitch);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Same(beforeFacts.Connection, afterFacts.Connection);
        Assert.Equal(beforeFacts.ContextRental, afterFacts.ContextRental);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Same(beforeFacts.NativeTransaction, afterFacts.NativeTransaction);
    }

    private static void AssertNoTransactionControl(
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase));
    }

    private static async Task WriteHostSentinelAsync(
        WriterReadBasisContext host,
        CancellationToken cancellationToken
    ) => await host
        .Sentinels
        .Where(row => row.Id == 1)
        .ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, "host-pending"), cancellationToken);

    private static async Task<int> CommitPayloadChangeAsync(
        WriterReadBasisFixture fixture,
        CancellationToken cancellationToken
    )
    {
        await using var writer = fixture.CreateContext();
        await using var transaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var changed = await writer
            .Nodes
            .Where(row => row.StorageId == 101)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Payload, "after")
                    .SetProperty(row => row.Version, 2L),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return changed;
    }
}
