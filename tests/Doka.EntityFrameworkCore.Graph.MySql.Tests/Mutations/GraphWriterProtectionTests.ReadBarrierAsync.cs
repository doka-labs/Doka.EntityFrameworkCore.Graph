namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Separates compatible barriers and exclusive contention while retaining an old RR view.</summary>
    [Theory]
    [MemberData(nameof(BooleanCases))]
    public async Task ReadBarrierAsync_BarrierLifetime_DoesNotRefreshOldRrAndSeparatesSharedFromExclusiveAccess(
        string target,
        bool exclusive
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.RepeatableRead, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Value, "host-barrier-pending"),
                cancellationToken);

        await holder.CreateSavepointAsync("graph_barrier", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);

        await using (var change = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await ReadBarrierAsync(writer, exclusive: false, cancellationToken);
            await writer
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "barrier-after")
                        .SetProperty(row => row.Version, 2L),
                    cancellationToken);

            await change.CommitAsync(cancellationToken);
        }

        await ReadBarrierAsync(host, exclusive: false, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        Task<string>? pending = null;
        WriterLockWaitObservation? wait = null;
        WriterSessionFacts? held;
        WriterReadRow? repeated;
        string? ownSentinel;
        string? barrier = null;
        var hostEnded = false;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = ReadBarrierAsync(writer, exclusive, watchdog.Token);

            if (exclusive)
            {
                wait = await WriterReadBasisFixture.WaitForLockAsync(
                    observer,
                    pending,
                    writerFacts.ConnectionId,
                    before.ConnectionId,
                    watchdog.Token);
            }
            else
            {
                barrier = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
            }

            repeated = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
            ownSentinel = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            await holder.RollbackToSavepointAsync("graph_barrier", cancellationToken);
            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;

            if (exclusive)
            {
                barrier = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
            }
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

        var fresh = await fixture.ReadFreshNodeAsync(7, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        WriteEvidence(
            "barrier barrier "
            + (exclusive
                ? "exclusive"
                : "shared"),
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
            "before",
            Assert.IsType<WriterReadRow>(old)
                .Payload);

        Assert.Equal(old, repeated);
        Assert.Equal(
            "barrier-after",
            Assert.IsType<WriterReadRow>(fresh)
                .Payload);

        Assert.Equal("host-barrier-pending", ownSentinel);
        Assert.Equal("barrier-before", barrier);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));

        if (exclusive)
        {
            AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterSentinels");
        }
        else
        {
            Assert.Null(wait);
        }

        AssertReadersClosed(fixture, host, writer, observer);
    }
}
