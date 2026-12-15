namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Distinguishes an actual covering-secondary plan from a complete payload lock.</summary>
    [Theory]
    [MemberData(nameof(IsolationProfiles))]
    public async Task ExecuteUpdateAsync_CoveringSecondary_ShareControlRecordsItsActualClusteredWriteConflict(
        string target,
        string isolation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        var selected = Enum.Parse<IsolationLevel>(isolation);
        await OpenActorsAsync(host, writer, observer, selected, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(selected, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var plan = await ExplainPointAsync(host, keyOnly: true, cancellationToken);
        var locator = await WriterReadBasisFixture.LockPhysicalKeyAsync(
            host,
            7,
            WriterReadBasisFixture.OtherTenantNodeId,
            WriterReadLock.Share,
            cancellationToken);

        var canonicalIndex = CanonicalIndexName(host);

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        int affected;
        var hostEnded = false;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = writer
                .Nodes
                .Where(row => row.StorageId == 105)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Payload, "covering-writer"),
                    watchdog.Token);

            wait = await ObserveCompletionOrWaitAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);

            if (wait is null)
            {
                // WHY: Successful completion while H remains active is positive evidence, not a timeout-based guess.
                affected = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
                await holder.RollbackAsync(cancellationToken);
                hostEnded = true;
            }
            else
            {
                await holder.RollbackAsync(cancellationToken);
                hostEnded = true;
                affected = await pending;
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

        WriteEvidence(
            "clustered-row protection covering " + isolation,
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        _output.WriteLine("covering plan=" + JsonSerializer.Serialize(plan));

        // Assert
        Assert.Equal(105, locator);
        Assert.Equal(1, affected);
        Assert.True(HasCoveringIndex(plan, canonicalIndex));
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));

        // WHY: All four pinned MariaDB patches allow this payload UPDATE under both tested isolations.
        // The key-only covering projection does not substitute for complete physical-row protection.
        Assert.Null(wait);

        AssertReadersClosed(fixture, host, writer, observer);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Separates statement-local1062 from full rollback and observes retained row locks.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteUpdateAsync_DuplicateStatement_IsSavepointRecoverableButRetainsTheAcquiredRowLock(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.RepeatableRead, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Value, "host-before-savepoint"),
                cancellationToken);

        await holder.CreateSavepointAsync("graph_local", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        WriterReadRow? locked;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? preserved;
        Exception? statementError;
        Exception? savepointError;
        string? ownFirst;
        string? ownSecond;
        Task<int>? pending = null;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            await host
                .Sentinels
                .Where(row => row.Id == 2)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Value, "after-savepoint"),
                    cancellationToken);

            locked = await ReadMappedAsync(
                host,
                WriterReadBasisFixture.OtherTenantNodeId,
                WriterReadLock.Share,
                cancellationToken);

            statementError = await Record.ExceptionAsync(() => host.Database.ExecuteSqlInterpolatedAsync(

                // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
                // ReSharper disable once StringLiteralAsInterpolationArgument
                $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
                cancellationToken));

            savepointError =
                await Record.ExceptionAsync(() => holder.RollbackToSavepointAsync("graph_local", cancellationToken));

            preserved = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            ownFirst = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            ownSecond = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 2)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            pending = writer
                .Nodes
                .Where(row => row.StorageId == 105)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Payload, "after-local-rollback"),
                    watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            await holder.CommitAsync(cancellationToken);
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

        var committedFirst = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var committedSecond = await fixture.ReadFreshSentinelAsync(2, cancellationToken);
        WriteEvidence(
            "duplicate statement statement-local",
            target,
            before,
            preserved,
            wait,
            fixture,
            host,
            writer,
            observer);

        WriteError("originating", statementError);
        WriteError("savepoint-cleanup", savepointError);

        // Assert
        Assert.Equal(
            105,
            Assert.IsType<WriterReadRow>(locked)
                .StorageId);

        var duplicate = Assert.IsType<MySqlException>(statementError);
        Assert.Equal(1062, duplicate.Number);
        Assert.Equal("23000", duplicate.SqlState);
        Assert.Null(savepointError);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(preserved));
        Assert.Equal("host-before-savepoint", ownFirst);
        Assert.Equal("barrier-before", ownSecond);
        Assert.Equal("host-before-savepoint", committedFirst);
        Assert.Equal("barrier-before", committedSecond);
        Assert.Equal(1, affected);
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterNodes");
        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Observes implicit Serializable protection in a separate nested Rules query block.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteUpdateAsync_SerializableNestedExists_HoldsTheRuleAgainstALaterPayloadUpdate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.Serializable, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var ordinary = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        var admitted = await NestedRoot(host, WriterReadBasisFixture.PrimaryNodeId, locking: false)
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
            pending = writer
                .Rules
                .Where(row => row.StorageId == 1001)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Payload, "serializable-after-release"),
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

        WriteEvidence(
            "nested rule Serializable nested EXISTS",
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
            Assert.IsType<WriterReadRow>(ordinary)
                .Payload);

        Assert.True(admitted);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        Assert.Equal("SERIALIZABLE", held.SessionIsolation);
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterRules");
        AssertReadersClosed(fixture, host, writer, observer);
    }

    private static string CanonicalIndexName(
        WriterReadBasisContext host
    ) => WriterReadBasisFixture
        .NodeMetadata(host)
        .GetIndexes()
        .Single(index => index
            .Properties
            .Select(property => property.Name)
            .SequenceEqual(s_expectedStringGraphIdPublicId))
        .GetDatabaseName()!;
}
