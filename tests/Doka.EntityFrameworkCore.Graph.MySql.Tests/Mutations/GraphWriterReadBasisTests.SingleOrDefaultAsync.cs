namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    /// <summary>Changes capture and context values after each preceding awaited execution completes.</summary>
    [Theory]
    [MemberData(nameof(RootKinds))]
    public async Task
        SingleOrDefaultAsync_ReusedTypedAndNamedCurrentQueries_ApplyNewCaptureAndContextValuesBetweenCalls(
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
            "reused query reused "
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
}
