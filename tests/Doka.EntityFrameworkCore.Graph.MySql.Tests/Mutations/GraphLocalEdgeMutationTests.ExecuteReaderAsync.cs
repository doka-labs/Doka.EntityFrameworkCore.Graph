namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Independently observes native changed-owner locking under explicit OFF and ON settings.</summary>
    [Theory]
    [MemberData(nameof(NativeSnapshotCases))]
    public async Task ExecuteReaderAsync_RawNativeChangedOwnerLock_ObeysTheExplicitSnapshotProfile(
        string target,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);
        var originalSentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, snapshot, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT `Id`,`Revision`,`Incarnation` FROM `LocalProofOwners` WHERE `Id` = 7 FOR UPDATE";
        var found = false;
        string? current = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            found = await reader.ReadAsync(cancellationToken);

            if (found)
            {
                current = reader.GetString(1);
            }
        });

        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal("state-1001", baseline);

        if (snapshot && database.Target.IsMariaDb)
        {
            // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            Assert.True(failure is MySqlException, failure?.ToString());
            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1020, native.Number);
            Assert.Equal("HY000", native.SqlState);
            Assert.False(found);
            Assert.Null(current);
            Assert.False(active);
            Assert.Equal(originalSentinel, sentinel);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(found);
            Assert.Equal("state-1002", current);
            Assert.True(active);
            Assert.Equal("host-before", sentinel);
        }
    }
}
