namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    /// <summary>Uses EF's supported per-name filter configuration without replacing its filter pipeline.</summary>
    [Theory]
    [MemberData(nameof(NamedFilterCases))]
    public async Task SingleAsync_RV05DisablingOneNamed_FilterPreservesTheOtherFilterOnTheMappedCurrentRoot(
        string target,
        string profile,
        string disabledFilter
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

        var selectedId = disabledFilter == "Tenant"
            ? WriterReadBasisFixture.OtherTenantNodeId
            : WriterReadBasisFixture.DeletedNodeId;

        var excludedId = disabledFilter == "Tenant"
            ? WriterReadBasisFixture.DeletedNodeId
            : WriterReadBasisFixture.OtherTenantNodeId;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        using var observation = fixture.Probe.Observe();

        // Act
        var allowed = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        selectedId,
                        WriterReadLock.Share)
                    .IgnoreQueryFilters([disabledFilter])
                    .Where(row => row.Enabled))
            .SingleAsync(cancellationToken);

        var excluded = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .CurrentRoot(
                        host,
                        7,
                        excludedId,
                        WriterReadLock.Share)
                    .IgnoreQueryFilters([disabledFilter])
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var commands = fixture.Probe.Commands;
        await transaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "noncovered predicate IgnoreQueryFilters " + disabledFilter,
            target,
            profile,
            beforeFacts,
            afterFacts,
            null,
            allowed,
            null,
            null,
            null,
            null,
            null,
            commands,
            []);

        // Assert
        Assert.Equal(
            disabledFilter == "Tenant"
                ? new WriterReadRow(
                    105,
                    7,
                    WriterReadBasisFixture.OtherTenantNodeId,
                    2,
                    true,
                    false,
                    1,
                    "tenant-two-before")
                : new WriterReadRow(
                    104,
                    7,
                    WriterReadBasisFixture.DeletedNodeId,
                    1,
                    true,
                    true,
                    1,
                    "deleted-before"),
            allowed);

        Assert.Null(excluded);
        Assert.True(afterFacts.InTransaction);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(2, commands.Count(command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal)));
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
    }
}
