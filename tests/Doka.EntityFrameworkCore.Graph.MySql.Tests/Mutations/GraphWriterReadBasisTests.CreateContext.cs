namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Visits noncovered predicate values on the exact bounded physical identity.</summary>
    [Theory]
    [MemberData(nameof(PredicateChanges))]
    public async Task CreateContext_CurrentRoot_AppliesBothDirectionsOfSourceSoftDeleteAndTenantChanges(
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
        var expectedBefore = ExpectedPredicateBefore(property, admittedAfter);
        var expectedAfter = ExpectedPredicateAfter(expectedBefore, property, admittedAfter);
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var oldAdmission = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(host, 7, expectedBefore.PublicId)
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
            "noncovered predicate " + property + " admittedAfter=" + admittedAfter,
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

    private static WriterReadRow ExpectedPredicateBefore(
        string property,
        bool admittedAfter
    ) => admittedAfter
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

    private static WriterReadRow ExpectedPredicateAfter(
        WriterReadRow expectedBefore,
        string property,
        bool admittedAfter
    ) => expectedBefore with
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
}
