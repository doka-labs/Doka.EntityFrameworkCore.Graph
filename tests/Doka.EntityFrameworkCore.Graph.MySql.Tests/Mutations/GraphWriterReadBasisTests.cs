namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests fixed flat read-basis controls before any productive writer strategy is qualified.</summary>
public sealed class GraphWriterReadBasisTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses the existing isolated native servers and captures actual qualification evidence.</summary>
    public GraphWriterReadBasisTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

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

    /// <summary>RV01 establishes a genuine old mapped read view using independently committed literal values.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task CommitPayloadChangeAsync_Rv01OrdinaryRr_RemainsBeforeAfterAnExternalPayloadCommit(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var currentOracle = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            cancellationToken);

        using var observation = fixture.Probe.Observe();

        var repeated = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = await host
            .Sentinels
            .AsNoTracking()
            .Where(row => row.Id == 1)
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        var restored = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        WriteEvidence(
            "RV01",
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            repeated,
            currentOracle,
            ownSentinel,
            externalSentinel,
            null,
            null,
            commands,
            []);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(BeforeRow(), before);
        Assert.Equal(BeforeRow(), repeated);
        Assert.Equal(AfterRow(), currentOracle);
        Assert.Equal("host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        Assert.True(afterFacts.InTransaction);
        Assert.Equal("REPEATABLE-READ", afterFacts.SessionIsolation);
        Assert.Equal(
            profile == "Default"
                ? owned.Original.SnapshotIsolation
                : owned.Original.IsMariaDb && profile == "On",
            owned.Applied.SnapshotIsolation);

        Assert.Equal(beforeFacts.Autocommit, afterFacts.Autocommit);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(beforeFacts.OptimizerSwitch, afterFacts.OptimizerSwitch);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Same(beforeFacts.Connection, afterFacts.Connection);
        Assert.Equal(beforeFacts.ContextRental, afterFacts.ContextRental);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Same(beforeFacts.NativeTransaction, afterFacts.NativeTransaction);
        Assert.Equal(owned.Original.SnapshotIsolation, restored.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
    }

    /// <summary>RV02/03 visits the changed physical row independently of EF filter composition.</summary>
    [Theory]
    [MemberData(nameof(PhysicalLocks))]
    public async Task
        CommitPayloadChangeAsync_Rv02Rv03DirectPhysicalLock_ReportsCurrentValuesOrTheExactSnapshotConflict(
            string target,
            string profile,
            bool update
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var currentOracle = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            cancellationToken);

        var nativeStart = host.NativeCommands.Count;
        WriterReadRow? current = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () => current = await WriterReadBasisFixture.ReadNativeNodeAsync(
            host,
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            update
                ? WriterReadLock.Update
                : WriterReadLock.Share,
            cancellationToken));

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV02/RV03 direct "
            + (update
                ? "Update"
                : "Share"),
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            current,
            currentOracle,
            ownSentinel,
            externalSentinel,
            error,
            cleanup,
            commands,
            nativeCommands);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(BeforeRow(), before);
        Assert.Equal(AfterRow(), currentOracle);

        if (owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(current);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(AfterRow(), current);
            Assert.True(afterFacts.InTransaction);
            Assert.Equal("host-pending", ownSentinel);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Equal("REPEATABLE-READ", afterFacts.SessionIsolation);
        Assert.Equal(
            profile == "Default"
                ? owned.Original.SnapshotIsolation
                : owned.Original.IsMariaDb && profile == "On",
            owned.Applied.SnapshotIsolation);

        Assert.Equal(beforeFacts.Autocommit, afterFacts.Autocommit);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(beforeFacts.OptimizerSwitch, afterFacts.OptimizerSwitch);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Same(beforeFacts.Connection, afterFacts.Connection);
        Assert.Equal(beforeFacts.ContextRental, afterFacts.ContextRental);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Same(beforeFacts.NativeTransaction, afterFacts.NativeTransaction);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        var physical = Assert.Single(
            nativeCommands,
            command => command.Sql.Contains(
                "`WriterNodes`",
                StringComparison.Ordinal));

        Assert.Contains(
            update
                ? " FOR UPDATE"
                : " LOCK IN SHARE MODE",
            physical.Sql,
            StringComparison.Ordinal);

        Assert.Equal(2, physical.Parameters.Count);
        Assert.Equal(
            7L,
            Assert.IsType<long>(
                Assert.Single(
                        physical.Parameters,
                        parameter => parameter.Name.TrimStart('@') == "graph")
                    .Value));

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase));
    }

    /// <summary>RV04 compares independent derived shapes against a separately committed oracle.</summary>
    [Theory]
    [MemberData(nameof(DerivedControls))]
    public async Task CommitPayloadChangeAsync_Rv04MappedLockingRootAndNativeDerived_ControlDoNotAdmitAnOldPayload(
        string target,
        string profile,
        bool update,
        bool nativeDerived
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var currentOracle = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            cancellationToken);

        var nativeStart = host.NativeCommands.Count;
        var locking = update
            ? WriterReadLock.Update
            : WriterReadLock.Share;

        WriterReadRow? current = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
        {
            current = nativeDerived
                ? await WriterReadBasisFixture.ReadNativeNodeAsync(
                    host,
                    7,
                    WriterReadBasisFixture.PrimaryNodeId,
                    locking,
                    cancellationToken,
                    derived: true)
                : await WriterReadBasisFixture
                    .ProjectNodes(
                        WriterReadBasisFixture
                            .CurrentRoot(
                                host,
                                7,
                                WriterReadBasisFixture.PrimaryNodeId,
                                locking)
                            .Where(row => row.Enabled))
                    .SingleOrDefaultAsync(cancellationToken);
        });

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var candidateCommands = (nativeDerived
                ? nativeCommands
                : commands)
            .Where(command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal))
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV04 "
            + (nativeDerived
                ? "native-derived"
                : "mapped-EF")
            + (update
                ? " Update"
                : " Share"),
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            current,
            currentOracle,
            ownSentinel,
            externalSentinel,
            error,
            cleanup,
            commands,
            nativeCommands);

        _output.WriteLine("Qualification limit: flat root only; nested visibility and retained locks unproved.");

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(BeforeRow(), before);
        Assert.Equal(AfterRow(), currentOracle);

        if (owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(current);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(AfterRow(), current);
            Assert.True(afterFacts.InTransaction);
            Assert.Equal("host-pending", ownSentinel);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Equal("REPEATABLE-READ", afterFacts.SessionIsolation);
        Assert.Equal(
            profile == "Default"
                ? owned.Original.SnapshotIsolation
                : owned.Original.IsMariaDb && profile == "On",
            owned.Applied.SnapshotIsolation);

        Assert.Equal(beforeFacts.Autocommit, afterFacts.Autocommit);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(beforeFacts.OptimizerSwitch, afterFacts.OptimizerSwitch);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Same(beforeFacts.Connection, afterFacts.Connection);
        Assert.Equal(beforeFacts.ContextRental, afterFacts.ContextRental);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Same(beforeFacts.NativeTransaction, afterFacts.NativeTransaction);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        var candidate = Assert.Single(candidateCommands);
        Assert.Contains(
            update
                ? " FOR UPDATE"
                : " LOCK IN SHARE MODE",
            candidate.Sql,
            StringComparison.Ordinal);

        Assert.Contains("FROM (", candidate.Sql, StringComparison.Ordinal);
        Assert.Contains(
            candidate.Parameters,

            // WHY: Equals retains object dispatch for captured values; a constant pattern restricts their type.
            // ReSharper disable once MergeIntoPattern
            parameter => parameter.Name.TrimStart('@') == "graph"
                && parameter.DbType is DbType.Int64
                && Equals(parameter.Value, 7L));

        Assert.Contains(candidate.Parameters, parameter => parameter.Name.TrimStart('@') == "node");

        if (!nativeDerived)
        {
            Assert.Contains("`TenantId`", candidate.Sql, StringComparison.Ordinal);
            Assert.Contains("`Deleted`", candidate.Sql, StringComparison.Ordinal);
            Assert.Contains("`Enabled`", candidate.Sql, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase));
    }

    /// <summary>RV18 tests stale visibility separately from the protection owner's barrier-lifetime schedule.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task CommitPayloadChangeAsync_Rv18LockingAnUnchangedBarrierAfterTheOldView_DoesNotRefreshOrdinaryEf(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        await transaction.CreateSavepointAsync("writer_basis", cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var currentOracle = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            cancellationToken);

        var nativeStart = host.NativeCommands.Count;
        using var observation = fixture.Probe.Observe();

        await using var barrier = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        barrier.Transaction = transaction.GetDbTransaction();
        barrier.CommandText = "SELECT `Value` FROM `WriterSentinels` WHERE `Id` = @barrier LOCK IN SHARE MODE";
        var mapping = host.Model.FindEntityType(typeof(WriterReadSentinel))!.FindProperty("Id")!
            .GetRelationalTypeMapping();

        barrier.Parameters.Add(mapping.CreateParameter(barrier, "barrier", 2L, false));
        host.RecordNative(barrier, "scalar");
        var lockedBarrier = await barrier.ExecuteScalarAsync(cancellationToken);
        var repeated = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId)
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = await host
            .Sentinels
            .AsNoTracking()
            .Where(row => row.Id == 1)
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var savepointError = await Record.ExceptionAsync(() =>
            transaction.RollbackToSavepointAsync("writer_basis", cancellationToken));

        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV18 stale-view barrier",
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            repeated,
            currentOracle,
            ownSentinel,
            externalSentinel,
            null,
            savepointError,
            commands,
            nativeCommands);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal("barrier-before", Assert.IsType<string>(lockedBarrier));
        Assert.Equal(BeforeRow(), before);
        Assert.Equal(BeforeRow(), repeated);
        Assert.Equal(AfterRow(), currentOracle);
        Assert.Equal("host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Null(savepointError);
        Assert.True(afterFacts.InTransaction);
        Assert.Equal(
            profile == "Default"
                ? owned.Original.SnapshotIsolation
                : owned.Original.IsMariaDb && profile == "On",
            owned.Applied.SnapshotIsolation);

        Assert.Equal(beforeFacts.Autocommit, afterFacts.Autocommit);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(beforeFacts.SessionIsolation, afterFacts.SessionIsolation);
        Assert.Equal(beforeFacts.OptimizerSwitch, afterFacts.OptimizerSwitch);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Same(beforeFacts.Connection, afterFacts.Connection);
        Assert.Equal(beforeFacts.ContextRental, afterFacts.ContextRental);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Same(beforeFacts.NativeTransaction, afterFacts.NativeTransaction);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.Single(nativeCommands, command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase));
    }

    /// <summary>RV05 visits noncovered predicate values on the exact bounded physical identity.</summary>
    [Theory]
    [MemberData(nameof(PredicateChanges))]
    public async Task CreateContext_Rv05CurrentRoot_AppliesBothDirectionsOfSourceSoftDeleteAndTenantChanges(
        string target,
        string profile,
        string property,
        bool admittedAfter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var expectedBefore = admittedAfter
            ? property switch
            {
                "Enabled" => new WriterReadRow(
                    103,
                    7,
                    WriterReadBasisFixture.DisabledNodeId,
                    1,
                    false,
                    false,
                    1,
                    "disabled-before"),
                "Deleted" => new WriterReadRow(
                    104,
                    7,
                    WriterReadBasisFixture.DeletedNodeId,
                    1,
                    true,
                    true,
                    1,
                    "deleted-before"),
                "Tenant" => new WriterReadRow(
                    105,
                    7,
                    WriterReadBasisFixture.OtherTenantNodeId,
                    2,
                    true,
                    false,
                    1,
                    "tenant-two-before"),
                _ => throw new ArgumentOutOfRangeException(nameof(property)),
            }
            : BeforeRow();

        var expectedAfter = expectedBefore with
        {
            Enabled = property == "Enabled"
                ? admittedAfter
                : expectedBefore.Enabled,
            Deleted = property == "Deleted"
                ? !admittedAfter
                : expectedBefore.Deleted,
            TenantId = property switch
            {
                "Tenant" => admittedAfter switch
                {
                    true => 1,
                    _ => 2,
                },
                _ => expectedBefore.TenantId,
            },
            Version = 2,
            Payload = "predicate-after",
        };

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var oldAdmission = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(
                        host,
                        7,
                        expectedBefore.PublicId)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken);

        var before = await WriterReadBasisFixture.ReadNativeNodeAsync(
            host,
            7,
            expectedBefore.PublicId,
            WriterReadLock.None,
            cancellationToken);

        int changed;

        // Act
        await using (var writer = fixture.CreateContext())
        await using (var write = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            // WHY: Host updates deliberately include rows hidden by the very named filter being tested.
            var selected = writer
                .Nodes
                .IgnoreQueryFilters(["Tenant", "SoftDelete"])
                .Where(row => row.StorageId == expectedBefore.StorageId);

            changed = await selected.ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Enabled, expectedAfter.Enabled)
                    .SetProperty(row => row.Deleted, expectedAfter.Deleted)
                    .SetProperty(row => row.TenantId, expectedAfter.TenantId)
                    .SetProperty(row => row.Version, 2L)
                    .SetProperty(row => row.Payload, "predicate-after"),
                cancellationToken);

            await write.CommitAsync(cancellationToken);
        }

        var oracle = await fixture.ReadFreshNodeAsync(7, expectedBefore.PublicId, cancellationToken);
        WriterReadRow? admitted = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () => admitted = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(host, 7, expectedBefore.PublicId, WriterReadLock.Share)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken));

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV05 " + property + " admittedAfter=" + admittedAfter,
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            admitted,
            oracle,
            null,
            externalSentinel,
            error,
            cleanup,
            commands,
            []);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(expectedBefore, before);
        Assert.Equal(
            admittedAfter
                ? null
                : expectedBefore,
            oldAdmission);

        Assert.Equal(expectedAfter, oracle);

        if (owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(admitted);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(
                admittedAfter
                    ? expectedAfter
                    : null,
                admitted);

            Assert.True(afterFacts.InTransaction);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.Single(commands, command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal));
    }

    /// <summary>RV05 uses EF's supported per-name filter configuration without replacing its filter pipeline.</summary>
    [Theory]
    [MemberData(nameof(NamedFilterCases))]
    public async Task SingleAsync_RV05DisablingOneNamed_FilterPreservesTheOtherFilterOnTheMappedCurrentRoot(
        string target,
        string profile,
        string disabledFilter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var selectedId = disabledFilter == "Tenant"
            ? WriterReadBasisFixture.OtherTenantNodeId
            : WriterReadBasisFixture.DeletedNodeId;

        var excludedId = disabledFilter == "Tenant"
            ? WriterReadBasisFixture.DeletedNodeId
            : WriterReadBasisFixture.OtherTenantNodeId;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        using var observation = fixture.Probe.Observe();

        // Act
        var allowed = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        selectedId,
                        WriterReadLock.Share)
                    .IgnoreQueryFilters([disabledFilter])
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        var excluded = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        excludedId,
                        WriterReadLock.Share)
                    .IgnoreQueryFilters([disabledFilter])
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var commands = fixture.Probe.Commands;
        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV05 IgnoreQueryFilters " + disabledFilter,
            target,
            profile,
            beforeFacts,
            afterFacts,
            null,
            allowed,
            null,
            null,
            null,
            null,
            null,
            commands,
            []);

        // Assert
        Assert.Equal(
            disabledFilter == "Tenant"
                ? new WriterReadRow(
                    105,
                    7,
                    WriterReadBasisFixture.OtherTenantNodeId,
                    2,
                    true,
                    false,
                    1,
                    "tenant-two-before")
                : new WriterReadRow(
                    104,
                    7,
                    WriterReadBasisFixture.DeletedNodeId,
                    1,
                    true,
                    true,
                    1,
                    "deleted-before"),
            allowed);

        Assert.Null(excluded);
        Assert.True(afterFacts.InTransaction);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(2, commands.Count(command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal)));
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
    }

    /// <summary>RV06 distinguishes changed incarnations from unchanged and already executed own writes.</summary>
    [Theory]
    [MemberData(nameof(IncarnationReads))]
    public async Task ExecuteUpdateAsync_Rv06DeletedNewUnchangedAnd_OwnWrittenRowsKeepTheirDistinctNativeVisibility(
        string target,
        string profile,
        string change,
        string read
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        var extraId = WriterReadBasisFixture.InsertedNodeId;

        if (change == "deleted")
        {
            await using var seed = fixture.CreateContext();
            seed.Nodes.Add(
                new WriterReadNode
                {
                    StorageId = 106,
                    GraphId = 7,
                    PublicId = extraId,
                    TenantId = 1,
                    Enabled = true,
                    Version = 1,
                    Payload = "delete-before",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var id = change is "deleted" or "new"
            ? extraId
            : WriterReadBasisFixture.PrimaryNodeId;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(host, 7, id)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken);

        int changed;

        // Act
        if (change == "own")
        {
            changed = await host
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2L)
                        .SetProperty(row => row.Payload, "own-after"),
                    cancellationToken);
        }
        else
        {
            await using var writer = fixture.CreateContext();
            await using var write = await writer.Database.BeginTransactionAsync(cancellationToken);

            switch (change)
            {
                case "deleted":
                    changed = await writer
                        .Nodes
                        .Where(row => row.StorageId == 106)
                        .ExecuteDeleteAsync(cancellationToken);

                    break;
                case "new":
                    writer.Nodes.Add(
                        new WriterReadNode
                        {
                            StorageId = 106,
                            GraphId = 7,
                            PublicId = extraId,
                            TenantId = 1,
                            Enabled = true,
                            Version = 1,
                            Payload = "inserted-after",
                        });

                    changed = await writer.SaveChangesAsync(cancellationToken);
                    break;
                case "unchanged":
                    changed = await writer
                        .Nodes
                        .Where(row => row.StorageId == 102)
                        .ExecuteUpdateAsync(
                            update => update.SetProperty(row => row.Payload, "unrelated-after"),
                            cancellationToken);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(change));
            }

            await write.CommitAsync(cancellationToken);
        }

        var oracle = await fixture.ReadFreshNodeAsync(7, id, cancellationToken);
        var nativeStart = host.NativeCommands.Count;
        WriterReadRow? observed = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
        {
            observed = read switch
            {
                "ordinary" => await WriterReadBasisFixture
                    .ProjectNodes(
                        WriterReadBasisFixture
                            .OrdinaryRoot(host, 7, id)
                            .Where(row => row.Enabled))
                    .SingleOrDefaultAsync(cancellationToken),
                "mapped" => await WriterReadBasisFixture
                    .ProjectNodes(
                        WriterReadBasisFixture
                            .CurrentRoot(host, 7, id, WriterReadLock.Share)
                            .Where(row => row.Enabled))
                    .SingleOrDefaultAsync(cancellationToken),
                "native" => await WriterReadBasisFixture.ReadNativeNodeAsync(
                    host,
                    7,
                    id,
                    WriterReadLock.Share,
                    cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(read)),
            };
        });

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var sentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV06 " + change + " " + read,
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            observed,
            oracle,
            ownSentinel,
            sentinel,
            error,
            cleanup,
            commands,
            nativeCommands);

        // Assert
        var deletedBefore = new WriterReadRow(
            106,
            7,
            extraId,
            1,
            true,
            false,
            1,
            "delete-before");

        var insertedAfter = new WriterReadRow(
            106,
            7,
            extraId,
            1,
            true,
            false,
            1,
            "inserted-after");

        var ownAfter = BeforeRow() with
        {
            Version = 2,
            Payload = "own-after",
        };

        Assert.Equal(1, changed);
        Assert.Equal(
            change switch
            {
                "deleted" => deletedBefore,
                "new" => null,
                _ => BeforeRow(),
            },
            before);

        Assert.Equal(
            change switch
            {
                "deleted" => null,
                "new" => insertedAfter,
                _ => BeforeRow(),
            },
            oracle);

        if (read != "ordinary"
            && change == "new"
            && owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(observed);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            var expected = change switch
            {
                "deleted" => read == "ordinary"
                    ? deletedBefore
                    : null,
                "new" => read == "ordinary"
                    ? null
                    : insertedAfter,
                "unchanged" => BeforeRow(),
                "own" => ownAfter,
                _ => throw new ArgumentOutOfRangeException(nameof(change)),
            };

            Assert.Equal(expected, observed);
            Assert.True(afterFacts.InTransaction);
            Assert.Equal("host-pending", ownSentinel);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", sentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
    }

    /// <summary>RV07 does not credit a successful physical key lock as refreshing the ordinary outer read.</summary>
    [Theory]
    [MemberData(nameof(KeyReadControls))]
    public async Task CommitPayloadChangeAsync_Rv07KeyLockThenOrdinaryReadAndMappedKeySemijoin_RetainTheOldOuterPayload(
        string target,
        string profile,
        bool semijoin
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture.OrdinaryRoot(
                    host,
                    7,
                    WriterReadBasisFixture.PrimaryNodeId))
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var oracle = await fixture.ReadFreshNodeAsync(7, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        var nativeStart = host.NativeCommands.Count;
        WriterReadRow? observed = null;
        long? locator = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
        {
            var outer = WriterReadBasisFixture
                .OrdinaryRoot(host, 7, WriterReadBasisFixture.PrimaryNodeId)
                .Where(row => row.Enabled);

            if (semijoin)
            {
                var keys = WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId,
                        WriterReadLock.Share)
                    .Select(row => row.StorageId);

                outer = outer.Where(row => keys.Contains(row.StorageId));
            }
            else
            {
                locator = await WriterReadBasisFixture.LockPhysicalKeyAsync(
                    host,
                    7,
                    WriterReadBasisFixture.PrimaryNodeId,
                    WriterReadLock.Share,
                    cancellationToken);
            }

            observed = await WriterReadBasisFixture
                .ProjectNodes(outer)
                .SingleOrDefaultAsync(cancellationToken);
        });

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var sentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV07 "
            + (semijoin
                ? "EF-filtered mapped-key semijoin"
                : "pure physical-key then Q0"),
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            observed,
            oracle,
            ownSentinel,
            sentinel,
            error,
            cleanup,
            commands,
            nativeCommands);

        _output.WriteLine("physicalLocator=" + (locator?.ToString(CultureInfo.InvariantCulture) ?? "not-sampled"));
        _output.WriteLine("Qualification limit: key locking neither refreshes Q0 nor proves payload protection.");

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(BeforeRow(), before);
        Assert.Equal(AfterRow(), oracle);

        if (semijoin && owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(observed);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(BeforeRow(), observed);
            Assert.True(afterFacts.InTransaction);
            Assert.Equal("host-pending", ownSentinel);

            if (!semijoin)
            {
                Assert.Equal(101L, locator);
            }
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", sentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);

        if (semijoin)
        {
            Assert.DoesNotContain(
                nativeCommands,
                command => command.Sql.Contains(
                    "`WriterNodes`",
                    StringComparison.Ordinal));

            Assert.Single(commands, command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
        }
        else
        {
            var physicalKey = Assert.Single(
                nativeCommands,
                command => command.Sql.Contains(
                    "`WriterNodes`",
                    StringComparison.Ordinal));

            Assert.StartsWith("SELECT n.`StorageId` FROM ", physicalKey.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("Payload", physicalKey.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("TenantId", physicalKey.Sql, StringComparison.Ordinal);
        }
    }

    /// <summary>RV08 exposes the independent old rule view while the physically unchanged node is locked.</summary>
    [Theory]
    [MemberData(nameof(RuleDependencies))]
    public async Task CommitRuleChangeAsync_Rv08NodeLockAlone_DoesNotRefreshExplicitGlobalOrNavigationRulePredicates(
        string target,
        string profile,
        WriterReadFilterProfile filter,
        bool enabledAfter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(filters: filter);
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var node = enabledAfter
            ? WriterReadBasisFixture.SecondaryNodeId
            : WriterReadBasisFixture.PrimaryNodeId;

        var ruleId = enabledAfter
            ? 1002L
            : 1001L;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ordinary = WriterReadBasisFixture
            .OrdinaryRoot(host, 7, node)
            .Where(row => row.Enabled);

        if (filter is WriterReadFilterProfile.Flat)
        {
            // WHY: The EF query is executed inside this test while its captured Host context is still alive.
            // ReSharper disable once AccessToDisposedClosure
            ordinary = ordinary.Where(row => host.Rules.Any(rule => rule.GraphId == row.GraphId
                && rule.NodeStorageId == row.StorageId
                && rule.Enabled));
        }

        var oldAdmission = await WriterReadBasisFixture
            .ProjectNodes(ordinary)
            .SingleOrDefaultAsync(cancellationToken);

        var before = await WriterReadBasisFixture.ReadNativeNodeAsync(
            host,
            7,
            node,
            WriterReadLock.None,
            cancellationToken);

        var oldRule = await host
            .Rules
            .AsNoTracking()
            .Where(row => row.StorageId == ruleId)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitRuleChangeAsync(fixture, ruleId, enabledAfter, cancellationToken);
        var oracle = await fixture.ReadFreshNodeAsync(7, node, cancellationToken);
        bool freshRule;

        await using (var fresh = fixture.CreateContext())
        {
            freshRule = await fresh
                .Rules
                .AsNoTracking()
                .Where(row => row.StorageId == ruleId)
                .Select(row => row.Enabled)
                .SingleAsync(cancellationToken);
        }

        var current = WriterReadBasisFixture
            .CurrentRoot(host, 7, node, WriterReadLock.Share)
            .Where(row => row.Enabled);

        if (filter is WriterReadFilterProfile.Flat)
        {
            // WHY: The EF query is executed inside this test while its captured Host context is still alive.
            // ReSharper disable once AccessToDisposedClosure
            current = current.Where(row => host.Rules.Any(rule => rule.GraphId == row.GraphId
                && rule.NodeStorageId == row.StorageId
                && rule.Enabled));
        }

        WriterReadRow? admitted = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
            admitted = await WriterReadBasisFixture
                .ProjectNodes(current)
                .SingleOrDefaultAsync(cancellationToken));

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var sentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV08 " + filter + " ruleEnabledAfter=" + enabledAfter,
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            admitted,
            oracle,
            ownSentinel,
            sentinel,
            error,
            cleanup,
            commands,
            []);

        _output.WriteLine(
            "oldRule="
            + oldRule
            + "; freshRule="
            + freshRule
            + "; qualification=unqualified: node locking does not prove dependency visibility/protection");

        // Assert
        var expectedNode = enabledAfter
            ? new WriterReadRow(
                102,
                7,
                WriterReadBasisFixture.SecondaryNodeId,
                1,
                true,
                false,
                1,
                "second-before")
            : BeforeRow();

        Assert.Equal(1, changed);
        Assert.Equal(expectedNode, before);
        Assert.Equal(expectedNode, oracle);
        Assert.Equal(!enabledAfter, oldRule);
        Assert.Equal(enabledAfter, freshRule);
        Assert.Equal(
            enabledAfter
                ? null
                : expectedNode,
            oldAdmission);

        Assert.Null(error);
        Assert.Equal(oldAdmission, admitted);
        Assert.True(afterFacts.InTransaction);
        Assert.Null(cleanup);
        Assert.Equal("host-pending", ownSentinel);
        Assert.Equal("committed-before", sentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        var candidate = Assert.Single(
            commands,
            command => command.Sql.Contains(
                "`WriterNodes`",
                StringComparison.Ordinal));

        Assert.Contains("`WriterRules`", candidate.Sql, StringComparison.Ordinal);
        Assert.Contains("EXISTS", candidate.Sql, StringComparison.Ordinal);
        Assert.Contains("LOCK IN SHARE MODE", candidate.Sql, StringComparison.Ordinal);
    }

    /// <summary>RV08's native control locks the dependency's own query block without copying EF filters.</summary>
    [Theory]
    [MemberData(nameof(NativeRuleDirections))]
    public async Task CommitRuleChangeAsync_Rv08ExplicitNativeRuleLocking_HasItsOwnCurrentVisibilityAndConflictOutcome(
        string target,
        string profile,
        bool enabledAfter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var node = enabledAfter
            ? WriterReadBasisFixture.SecondaryNodeId
            : WriterReadBasisFixture.PrimaryNodeId;

        var ruleId = enabledAfter
            ? 1002L
            : 1001L;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(WriterReadBasisFixture.OrdinaryRoot(host, 7, node))
            .SingleAsync(cancellationToken);

        var oldRule = await host
            .Rules
            .AsNoTracking()
            .Where(row => row.StorageId == ruleId)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitRuleChangeAsync(fixture, ruleId, enabledAfter, cancellationToken);
        var oracle = await fixture.ReadFreshNodeAsync(7, node, cancellationToken);
        bool freshRule;

        await using (var fresh = fixture.CreateContext())
        {
            freshRule = await fresh
                .Rules
                .AsNoTracking()
                .Where(row => row.StorageId == ruleId)
                .Select(row => row.Enabled)
                .SingleAsync(cancellationToken);
        }

        var nativeStart = host.NativeCommands.Count;
        long? selectedStorageId = null;
        using var observation = fixture.Probe.Observe();

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = $$"""
            {{WriterReadBasisFixture.NodeSql(host, WriterReadLock.None)}} AND EXISTS (SELECT 1
            FROM `WriterRules` AS r
            WHERE r.`GraphId` = n.`GraphId` AND r.`NodeStorageId` = n.`StorageId` AND r.`TenantId` = @tenant AND
            r.`Enabled` AND NOT r.`Deleted` LOCK IN SHARE MODE) LOCK IN SHARE MODE
            """;

        foreach (var parameter in WriterReadBasisFixture.NodeParameters(host, 7, node))
        {
            command.Parameters.Add(parameter);
        }

        var tenantMapping = host.Model.FindEntityType(typeof(WriterReadRule))!.FindProperty("TenantId")!
            .GetRelationalTypeMapping();

        command.Parameters.Add(tenantMapping.CreateParameter(command, "tenant", 1L, false));
        host.RecordNative(command, "scalar");
        var error = await Record.ExceptionAsync(async () =>
        {
            var value = await command.ExecuteScalarAsync(cancellationToken);
            selectedStorageId = value is null or DBNull
                ? null
                : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        });

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var sentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV08 native dependency lock enabledAfter=" + enabledAfter,
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            null,
            oracle,
            null,
            sentinel,
            error,
            cleanup,
            [],
            nativeCommands);

        _output.WriteLine("oldRule=" + oldRule + "; selectedStorageId=" + selectedStorageId);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(before, oracle);
        Assert.Equal(!enabledAfter, oldRule);
        Assert.Equal(enabledAfter, freshRule);

        if (owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(selectedStorageId);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(
                enabledAfter
                    ? 102L
                    : null,
                selectedStorageId);

            Assert.True(afterFacts.InTransaction);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", sentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        var native = Assert.Single(
            nativeCommands,
            item => item.Sql.Contains(
                "`WriterRules`",
                StringComparison.Ordinal));

        Assert.Equal(2, Regex.Count(native.Sql, "LOCK IN SHARE MODE", RegexOptions.CultureInvariant));
    }

    /// <summary>RV09 changes capture and context values after each preceding awaited execution completes.</summary>
    [Theory]
    [MemberData(nameof(RootKinds))]
    public async Task
        SingleOrDefaultAsync_Rv09ReusedTypedAndNamedCurrentQueries_ApplyNewCaptureAndContextValuesBetweenCalls(
            string target,
            string profile,
            bool named
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        long minimumVersion = 1;
        var query = named
            ? WriterReadBasisFixture.ProjectNodes(
                WriterReadBasisFixture
                    .CurrentNamedRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId,
                        WriterReadLock.Share)

                    // WHY: The test deliberately changes this capture between separate executions to verify fresh
                    // parameter binding.
                    // ReSharper disable once AccessToModifiedClosure
                    .Where(row => row.Enabled && row.Version >= minimumVersion))
            : WriterReadBasisFixture.ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        WriterReadBasisFixture.PrimaryNodeId,
                        WriterReadLock.Share)

                    // WHY: The test deliberately changes this capture between separate executions to verify fresh
                    // parameter binding.
                    // ReSharper disable once AccessToModifiedClosure
                    .Where(row => row.Enabled && row.Version >= minimumVersion));

        using var observation = fixture.Probe.Observe();

        // Act
        var first = await query.SingleOrDefaultAsync(cancellationToken);
        minimumVersion = 2;
        var changedCapture = await query.SingleOrDefaultAsync(cancellationToken);
        minimumVersion = 1;
        host.TenantId = 2;
        var changedContext = await query.SingleOrDefaultAsync(cancellationToken);
        host.TenantId = 1;
        var restoredContext = await query.SingleOrDefaultAsync(cancellationToken);
        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var commands = fixture.Probe.Commands;
        var table = named
            ? "`WriterNamedNodes`"
            : "`WriterNodes`";

        var reads = commands
            .Where(command => command.Sql.Contains(table, StringComparison.Ordinal))
            .ToArray();

        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "RV09 reused "
            + (named
                ? "named"
                : "typed")
            + " current root",
            target,
            profile,
            beforeFacts,
            afterFacts,
            first,
            restoredContext,
            BeforeRow(),
            null,
            null,
            null,
            null,
            commands,
            []);

        // Assert
        Assert.Equal(BeforeRow(), first);
        Assert.Null(changedCapture);
        Assert.Null(changedContext);
        Assert.Equal(BeforeRow(), restoredContext);
        Assert.Equal(4, reads.Length);
        Assert.All(reads, read => Assert.Equal(reads[0].Sql, read.Sql));
        Assert.Contains(
            reads[0].Parameters,

            // WHY: Equals retains object dispatch for captured values; a constant pattern restricts their type.
            // ReSharper disable once MergeIntoPattern
            parameter => parameter.Name.Contains(
                    "minimumVersion",
                    StringComparison.Ordinal)
                && parameter.DbType is DbType.Int64
                && Equals(parameter.Value, 1L));

        Assert.Contains(
            reads[1].Parameters,

            // WHY: Equals retains object dispatch for captured values; a constant pattern restricts their type.
            // ReSharper disable once MergeIntoPattern
            parameter => parameter.Name.Contains(
                    "minimumVersion",
                    StringComparison.Ordinal)
                && parameter.DbType is DbType.Int64
                && Equals(parameter.Value, 2L));

        Assert.True(afterFacts.InTransaction);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
    }

    /// <summary>RV09 uses one real EF compiled delegate with shared metadata and different runtime tenants.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task ReadCompiledRowsAsync_Rv09CompiledQuery_DoesNotCaptureTheFirstContextTenantOrParameterValues(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var first = fixture.CreateContext(tenant: 1);
        await using var other = fixture.CreateContext(tenant: 2);
        var firstOwned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            first,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        var otherOwned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            other,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var otherTransaction = await other.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var compiled = EF.CompileAsyncQuery((WriterReadBasisContext executing, long graph, Guid node, long minimum) =>
            executing
                .Nodes
                .AsNoTracking()
                .Where(row => row.GraphId == graph && row.PublicId == node && row.Enabled && row.Version >= minimum)
                .Select(row => new WriterReadRow(
                    row.StorageId,
                    row.GraphId,
                    row.PublicId,
                    row.TenantId,
                    row.Enabled,
                    row.Deleted,
                    row.Version,
                    row.Payload)));

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(first, cancellationToken);
        using var observation = fixture.Probe.Observe();

        // Act
        var firstRows = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var otherExcluded = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var otherIncluded = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.OtherTenantNodeId, 1),
            cancellationToken);

        first.TenantId = 2;
        var firstChanged = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        first.TenantId = 1;
        var argumentChanged = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 2),
            cancellationToken);

        other.TenantId = 1;
        var otherChanged = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(first, cancellationToken);
        var otherFacts = await WriterReadBasisFixture.ReadSessionAsync(other, cancellationToken);
        var commands = fixture.Probe.Commands;
        await firstTransaction.RollbackAsync(cancellationToken);
        await otherTransaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await firstTransaction.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        await otherTransaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(first, firstOwned, cancellationToken);
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(other, otherOwned, cancellationToken);
        WriteEvidence(
            "RV09 actual EF compiled delegate",
            target,
            profile,
            beforeFacts,
            afterFacts,
            firstRows.SingleOrDefault(),
            otherChanged.SingleOrDefault(),
            BeforeRow(),
            null,
            null,
            null,
            null,
            commands,
            []);

        _output.WriteLine("otherContext=" + SessionEvidence(otherFacts));

        // Assert
        Assert.Equal(BeforeRow(), Assert.Single(firstRows));
        Assert.Empty(otherExcluded);
        Assert.Equal(
            new WriterReadRow(
                105,
                7,
                WriterReadBasisFixture.OtherTenantNodeId,
                2,
                true,
                false,
                1,
                "tenant-two-before"),
            Assert.Single(otherIncluded));

        Assert.Empty(firstChanged);
        Assert.Empty(argumentChanged);
        Assert.Equal(BeforeRow(), Assert.Single(otherChanged));
        Assert.Same(first.Model, other.Model);
        Assert.NotEqual(afterFacts.ConnectionId, otherFacts.ConnectionId);
        Assert.True(afterFacts.InTransaction);
        Assert.True(otherFacts.InTransaction);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, otherFacts.TrackedEntries);
        Assert.Equal(0, first.NativeOpenReaders);
        Assert.Equal(0, other.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.Equal(6, commands.Count(command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal)));
    }

    private static async Task<WriterReadRow[]> ReadCompiledRowsAsync(
        IAsyncEnumerable<WriterReadRow> rows,
        CancellationToken cancellationToken
    )
    {
        var values = new List<WriterReadRow>();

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

    private void WriteEvidence(
        string scenario,
        string target,
        string requestedProfile,
        WriterSessionFacts before,
        WriterSessionFacts after,
        WriterReadRow? old,
        WriterReadRow? observed,
        WriterReadRow? oracle,
        string? ownSentinel,
        string? externalSentinel,
        Exception? primary,
        Exception? cleanup,
        IReadOnlyList<NativeCommandObservation> efCommands,
        NativeCommandObservation[] nativeCommands
    )
    {
        _output.WriteLine(scenario + "; target=" + target + "; requestedProfile=" + requestedProfile);
        _output.WriteLine("before=" + SessionEvidence(before));
        _output.WriteLine("after=" + SessionEvidence(after));
        _output.WriteLine(
            "old="
            + JsonSerializer.Serialize(old)
            + "; observed="
            + JsonSerializer.Serialize(observed)
            + "; committedOracle="
            + JsonSerializer.Serialize(oracle));

        _output.WriteLine(
            "sentinelHost="
            + (ownSentinel ?? "not-sampled")
            + "; sentinelCommitted="
            + (externalSentinel ?? "absent"));

        _output.WriteLine(
            "primary="
            + (primary?.ToString() ?? "none")
            + "; nativeCode="
            + (primary is MySqlException native
                ? native.Number.ToString(CultureInfo.InvariantCulture)
                : "none")
            + "; sqlState="
            + (primary is MySqlException sql
                ? sql.SqlState
                : "none"));

        _output.WriteLine("cleanup=" + (cleanup?.ToString() ?? "none"));

        // WHY: Report the supplied EF command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < efCommands.Count; commandIndex++)
        {
            var command = efCommands[commandIndex];
            _output.WriteLine("EF " + JsonSerializer.Serialize(command));
        }

        foreach (var command in nativeCommands)
        {
            _output.WriteLine("ADO " + JsonSerializer.Serialize(command));
        }
    }

    private static string SessionEvidence(
        WriterSessionFacts facts
    ) => JsonSerializer.Serialize(
        new
        {
            facts.Version,
            facts.SessionIsolation,
            facts.Autocommit,
            facts.SnapshotIsolation,
            facts.OptimizerSwitch,
            facts.InTransaction,
            facts.ConnectionId,
            facts.ContextRental,
            facts.TransactionId,
            facts.TrackedEntries,
        });
}
