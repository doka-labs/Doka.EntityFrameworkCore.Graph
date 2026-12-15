namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Compares independent derived shapes against a separately committed oracle.</summary>
    [Theory]
    [MemberData(nameof(DerivedControls))]
    public async Task CommitPayloadChangeAsync_MappedLockingRootAndNativeDerived_ControlDoNotAdmitAnOldPayload(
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
        var before = await EnabledPrimaryOrdinaryNodes(host)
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
                            .CurrentRoot(host, 7, WriterReadBasisFixture.PrimaryNodeId, locking)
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
            "derived shape "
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
        AssertAppliedSnapshotProfile(owned, profile);
        AssertSessionIdentityRetained(beforeFacts, afterFacts);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        AssertDerivedCandidate(candidateCommands, update, nativeDerived);
        AssertNoTransactionControl(commands);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Tests stale visibility separately from the protection owner's barrier-lifetime schedule.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task CommitPayloadChangeAsync_LockingAnUnchangedBarrierAfterTheOldView_DoesNotRefreshOrdinaryEf(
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
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var savepointError =
            await Record.ExceptionAsync(() => transaction.RollbackToSavepointAsync("writer_basis", cancellationToken));

        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "barrier stale-view barrier",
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
        AssertAppliedSnapshotProfile(owned, profile);
        Assert.Equal(beforeFacts.SessionIsolation, afterFacts.SessionIsolation);
        AssertSessionIdentityRetained(beforeFacts, afterFacts);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.Single(nativeCommands, command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
        AssertNoTransactionControl(commands);
    }

    private static void AssertDerivedCandidate(
        NativeCommandObservation[] candidateCommands,
        bool update,
        bool nativeDerived
    )
    {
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
    }
}
