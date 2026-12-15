namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Proves retained clustered-row protection using unindexed writes and an orphan delete.</summary>
    [Theory]
    [MemberData(nameof(RowLocks))]
    public async Task ExecuteDeleteAsync_AdmittedPayloadProjection_ProtectsThePhysicalRowUntilHostEnd(
        string target,
        string isolation,
        bool updateLock,
        bool delete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);

        // WHY: Tenant two's admitted node105 has no restrictive Rule/Edge FK that could mask DELETE protection.
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        var selected = Enum.Parse<IsolationLevel>(isolation);
        await OpenActorsAsync(host, writer, observer, selected, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(selected, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var admitted = await ReadMappedAsync(
            host,
            WriterReadBasisFixture.OtherTenantNodeId,
            updateLock
                ? WriterReadLock.Update
                : WriterReadLock.Share,
            cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = delete
                ? writer
                    .Nodes
                    .Where(row => row.StorageId == 105)
                    .ExecuteDeleteAsync(watchdog.Token)
                : writer
                    .Nodes
                    .Where(row => row.StorageId == 105)
                    .ExecuteUpdateAsync(
                        update => update.SetProperty(row => row.Payload, "writer-after-release"),
                        watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        var current = await fixture.ReadFreshNodeAsync(7, WriterReadBasisFixture.OtherTenantNodeId, cancellationToken);

        WriteEvidence(
            "clustered-row protection "
            + isolation
            + (updateLock
                ? " update-lock"
                : " share-lock")
            + (delete
                ? " delete"
                : " payload-update"),
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.Equal(
            "tenant-two-before",
            Assert.IsType<WriterReadRow>(admitted)
                .Payload);

        Assert.Equal(105, admitted.StorageId);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterNodes");

        if (delete)
        {
            Assert.Null(current);
        }
        else
        {
            Assert.Equal(
                "writer-after-release",
                Assert.IsType<WriterReadRow>(current)
                    .Payload);
        }

        AssertReadersClosed(fixture, host, writer, observer);
    }
}
