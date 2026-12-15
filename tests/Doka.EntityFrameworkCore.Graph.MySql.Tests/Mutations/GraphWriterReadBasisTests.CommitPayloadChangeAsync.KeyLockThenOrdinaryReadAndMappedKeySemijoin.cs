namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Does not credit a successful physical key lock as refreshing the ordinary outer read.</summary>
    [Theory]
    [MemberData(nameof(KeyReadControls))]
    public async Task CommitPayloadChangeAsync_KeyLockThenOrdinaryReadAndMappedKeySemijoin_RetainTheOldOuterPayload(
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
            .ProjectNodes(WriterReadBasisFixture.OrdinaryRoot(host, 7, WriterReadBasisFixture.PrimaryNodeId))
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
                    .CurrentRoot(host, 7, WriterReadBasisFixture.PrimaryNodeId, WriterReadLock.Share)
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
            "key lock "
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
        AssertKeyLockCommands(commands, nativeCommands, semijoin);
    }

    private static void AssertKeyLockCommands(
        IReadOnlyList<NativeCommandObservation> commands,
        NativeCommandObservation[] nativeCommands,
        bool semijoin
    )
    {
        if (semijoin)
        {
            Assert.DoesNotContain(
                nativeCommands,
                command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal));

            Assert.Single(commands, command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
        }
        else
        {
            var physicalKey = Assert.Single(
                nativeCommands,
                command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal));

            Assert.StartsWith("SELECT n.`StorageId` FROM ", physicalKey.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("Payload", physicalKey.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("TenantId", physicalKey.Sql, StringComparison.Ordinal);
        }
    }
}
