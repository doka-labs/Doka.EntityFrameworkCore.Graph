namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    /// <summary>Proves that a locked node does not protect independent Rules absence under RC.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertOrphanRuleAsync_RcNodeLock_DoesNotPreventACommittedRulePhantomBetweenStatements(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Default,
            cancellationToken,
            IsolationLevel.ReadCommitted);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var absent = AbsenceRoot(host, locking: true);
        var initiallyAdmitted = await absent.AnyAsync(cancellationToken);
        using var observation = fixture.Probe.Observe();

        using var watchdog = Watchdog(cancellationToken);

        // Act
        var changed = await InsertOrphanRuleAsync(writer, watchdog.Token);
        var held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var repeated = await AbsenceRoot(host, locking: true)
            .AnyAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        WriteEvidence(
            "rule admission RC unprotected absence",
            target,
            before,
            held,
            null,
            fixture,
            host,
            writer);

        // Assert
        Assert.True(initiallyAdmitted);
        Assert.Equal(1, changed);
        Assert.False(repeated);
        AssertHeldSession(before, held);
        Assert.Equal("READ-COMMITTED", held.SessionIsolation);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Observes real next-key/range protection for nested Rules NOT EXISTS.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertOrphanRuleAsync_SerializableNotexists_BlocksANewRuleUntilTheHostReleasesItsRange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.Serializable, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var admitted = await AbsenceRoot(host, locking: false)
            .AnyAsync(cancellationToken);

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
            pending = InsertOrphanRuleAsync(writer, watchdog.Token);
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

        WriteEvidence(
            "nested rule Serializable NOT EXISTS",
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.True(admitted);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        var native = Assert.IsType<WriterLockWaitObservation>(wait);
        AssertPhysicalWait(native, before, writerFacts, "WriterRules");

        // WHY: A supremum gap need not print a GAP suffix; a blocked new record proves the absence boundary.
        Assert.Equal("RECORD", native.Requested.Type);
        AssertReadersClosed(fixture, host, writer, observer);
    }
}
