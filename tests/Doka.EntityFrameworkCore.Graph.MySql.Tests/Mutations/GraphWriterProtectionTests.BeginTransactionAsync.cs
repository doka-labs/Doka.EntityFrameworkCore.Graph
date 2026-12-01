namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    /// <summary>Checks both rule-admission directions through ordinary and mapped RC statements.</summary>
    [Theory]
    [MemberData(nameof(BooleanCases))]
    public async Task BeginTransactionAsync_RcStatements_SeeNewCommittedNodeAndNestedRuleValues(
        string target,
        bool becomesEnabled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Default,
            cancellationToken,
            IsolationLevel.ReadCommitted);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var key = becomesEnabled
            ? WriterReadBasisFixture.SecondaryNodeId
            : WriterReadBasisFixture.PrimaryNodeId;

        var storage = becomesEnabled
            ? 102L
            : 101L;

        var rule = becomesEnabled
            ? 1002L
            : 1001L;

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var initialNode = await ReadOrdinaryAsync(host, key, cancellationToken);
        var initialAdmission = await NestedRoot(host, key, locking: false)
            .AnyAsync(cancellationToken);

        using var observation = fixture.Probe.Observe();

        // Act
        await using (var change = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await writer
                .Nodes
                .Where(row => row.StorageId == storage)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "RC-after")
                        .SetProperty(row => row.Version, 2L),
                    cancellationToken);

            await writer
                .Rules
                .Where(row => row.StorageId == rule)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Enabled, becomesEnabled),
                    cancellationToken);

            await change.CommitAsync(cancellationToken);
        }

        var ordinary = await ReadOrdinaryAsync(host, key, cancellationToken);
        var ordinaryAdmission = await NestedRoot(host, key, locking: false)
            .AnyAsync(cancellationToken);

        var currentAdmission = await NestedRoot(host, key, locking: true)
            .AnyAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        WriteEvidence(
            "rule admission RC fresh " + becomesEnabled,
            target,
            before,
            after,
            null,
            fixture,
            host,
            writer);

        // Assert
        Assert.NotNull(initialNode);
        Assert.Equal(!becomesEnabled, initialAdmission);
        Assert.Equal(
            "RC-after",
            Assert.IsType<WriterReadRow>(ordinary)
                .Payload);

        Assert.Equal(2, ordinary.Version);
        Assert.Equal(becomesEnabled, ordinaryAdmission);
        Assert.Equal(becomesEnabled, currentAdmission);
        AssertHeldSession(before, after);
        Assert.Equal("READ-COMMITTED", after.SessionIsolation);
        AssertReadersClosed(fixture, host, writer);
    }
}
