namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Exposes the independent old rule view while the physically unchanged node is locked.</summary>
    [Theory]
    [MemberData(nameof(RuleDependencies))]
    public async Task CommitRuleChangeAsync_NodeLockAlone_DoesNotRefreshExplicitGlobalOrNavigationRulePredicates(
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

        var error = await Record.ExceptionAsync(async () => admitted = await WriterReadBasisFixture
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
            "old rule view " + filter + " ruleEnabledAfter=" + enabledAfter,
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
        var expectedNode = ExpectedRuleNode(enabledAfter);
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
            command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal));

        Assert.Contains("`WriterRules`", candidate.Sql, StringComparison.Ordinal);
        Assert.Contains("EXISTS", candidate.Sql, StringComparison.Ordinal);
        Assert.Contains("LOCK IN SHARE MODE", candidate.Sql, StringComparison.Ordinal);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>The native control locks the dependency's own query block without copying EF filters.</summary>
    [Theory]
    [MemberData(nameof(NativeRuleDirections))]
    public async Task CommitRuleChangeAsync_ExplicitNativeRuleLocking_HasItsOwnCurrentVisibilityAndConflictOutcome(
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

        PrepareNativeRuleCommand(command, host, transaction, node);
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
            "old rule view native dependency lock enabledAfter=" + enabledAfter,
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
            item => item.Sql.Contains("`WriterRules`", StringComparison.Ordinal));

        Assert.Equal(2, Regex.Count(native.Sql, "LOCK IN SHARE MODE", RegexOptions.CultureInvariant));
    }

    private static WriterReadRow ExpectedRuleNode(
        bool enabledAfter
    ) => enabledAfter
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

    private static void PrepareNativeRuleCommand(
        DbCommand command,
        WriterReadBasisContext host,
        IDbContextTransaction transaction,
        Guid node
    )
    {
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
    }
}
