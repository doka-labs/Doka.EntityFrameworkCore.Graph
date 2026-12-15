namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses one real EF compiled delegate with shared metadata and different runtime tenants.</summary>
    [Theory]
    [MemberData(nameof(SessionProfiles))]
    public async Task ReadCompiledRowsAsync_CompiledQuery_DoesNotCaptureTheFirstContextTenantOrParameterValues(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var first = fixture.CreateContext(tenant: 1);

        // WHY: EF keeps models in a size-limited memory cache that this assembly's tests share and skips storing a
        // model when it is full, so the shared model is passed explicitly instead of through that cache.
        await using var other = fixture.CreateContext(tenant: 2, model: first.Model);
        var firstOwned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            first,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        var otherOwned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            other,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var otherTransaction = await other.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var compiled = CompileEnabledNodeQuery();
        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(first, cancellationToken);
        using var observation = fixture.Probe.Observe();

        // Act
        var firstRows = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var otherExcluded = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var otherIncluded = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.OtherTenantNodeId, 1),
            cancellationToken);

        first.TenantId = 2;
        var firstChanged = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        first.TenantId = 1;
        var argumentChanged = await ReadCompiledRowsAsync(
            compiled(first, 7, WriterReadBasisFixture.PrimaryNodeId, 2),
            cancellationToken);

        other.TenantId = 1;
        var otherChanged = await ReadCompiledRowsAsync(
            compiled(other, 7, WriterReadBasisFixture.PrimaryNodeId, 1),
            cancellationToken);

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(first, cancellationToken);
        var otherFacts = await WriterReadBasisFixture.ReadSessionAsync(other, cancellationToken);
        var commands = fixture.Probe.Commands;
        await firstTransaction.RollbackAsync(cancellationToken);
        await otherTransaction.RollbackAsync(cancellationToken);

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await firstTransaction.DisposeAsync();

        // WHY: The transaction wrapper is disposed before the session isolation and read view are restored.
        // ReSharper disable once DisposeOnUsingVariable
        await otherTransaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(first, firstOwned, cancellationToken);
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(other, otherOwned, cancellationToken);
        WriteEvidence(
            "reused query actual EF compiled delegate",
            target,
            profile,
            beforeFacts,
            afterFacts,
            firstRows.SingleOrDefault(),
            otherChanged.SingleOrDefault(),
            BeforeRow(),
            null,
            null,
            null,
            null,
            commands,
            []);

        _output.WriteLine("otherContext=" + SessionEvidence(otherFacts));

        // Assert
        Assert.Equal(BeforeRow(), Assert.Single(firstRows));
        Assert.Empty(otherExcluded);
        Assert.Equal(OtherTenantRow(), Assert.Single(otherIncluded));
        Assert.Empty(firstChanged);
        Assert.Empty(argumentChanged);
        Assert.Equal(BeforeRow(), Assert.Single(otherChanged));
        Assert.Same(first.Model, other.Model);
        Assert.NotEqual(afterFacts.ConnectionId, otherFacts.ConnectionId);
        Assert.True(afterFacts.InTransaction);
        Assert.True(otherFacts.InTransaction);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, otherFacts.TrackedEntries);
        Assert.Equal(0, first.NativeOpenReaders);
        Assert.Equal(0, other.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.Equal(6, commands.Count(command => command.Sql.Contains("`WriterNodes`", StringComparison.Ordinal)));
    }

    private static Func<WriterReadBasisContext, long, Guid, long, IAsyncEnumerable<WriterReadRow>>
        CompileEnabledNodeQuery()
        => EF.CompileAsyncQuery((WriterReadBasisContext executing, long graph, Guid node, long minimum) => executing
            .Nodes
            .AsNoTracking()
            .Where(row => row.GraphId == graph && row.PublicId == node && row.Enabled && row.Version >= minimum)
            .Select(row => new WriterReadRow(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.TenantId,
                row.Enabled,
                row.Deleted,
                row.Version,
                row.Payload)));

    private static WriterReadRow OtherTenantRow() => new(
        105,
        7,
        WriterReadBasisFixture.OtherTenantNodeId,
        2,
        true,
        false,
        1,
        "tenant-two-before");
}
