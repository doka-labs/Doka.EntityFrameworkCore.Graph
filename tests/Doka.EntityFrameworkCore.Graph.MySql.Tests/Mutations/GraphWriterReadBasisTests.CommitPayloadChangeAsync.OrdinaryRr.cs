namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    /// <summary>Establishes a genuine old mapped read view using independently committed literal values.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task CommitPayloadChangeAsync_OrdinaryRr_RemainsBeforeAfterAnExternalPayloadCommit(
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
        var before = await EnabledPrimaryOrdinaryNodes(host)
            .SingleAsync(cancellationToken);

        // Act
        var changed = await CommitPayloadChangeAsync(fixture, cancellationToken);
        var currentOracle = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.PrimaryNodeId,
            cancellationToken);

        using var observation = fixture.Probe.Observe();

        var repeated = await EnabledPrimaryOrdinaryNodes(host)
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
            "old read view",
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
        AssertAppliedSnapshotProfile(owned, profile);
        AssertSessionIdentityRetained(beforeFacts, afterFacts);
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Visits the changed physical row independently of EF filter composition.</summary>
    [Theory]
    [MemberData(nameof(PhysicalLocks))]
    public async Task CommitPayloadChangeAsync_DirectPhysicalLock_ReportsCurrentValuesOrTheExactSnapshotConflict(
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
        var before = await EnabledPrimaryOrdinaryNodes(host)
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
            "changed physical row direct "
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
        AssertAppliedSnapshotProfile(owned, profile);
        AssertSessionIdentityRetained(beforeFacts, afterFacts);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        AssertPhysicalLockCommand(nativeCommands, update);
        AssertNoTransactionControl(commands);
    }

    private static void AssertPhysicalLockCommand(
        IReadOnlyList<NativeCommandObservation> nativeCommands,
        bool update
    )
    {
        var physical = Assert.Single(
            nativeCommands,
            command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal));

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
                Assert.Single(physical.Parameters, parameter => parameter.Name.TrimStart('@') == "graph")
                    .Value));
    }
}
