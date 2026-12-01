namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackToSavepointAsync_UnknownHostSavepointRollback_TaintsTheEpochWithoutClaimingCompletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection());
        await host.CreateSavepointAsync("host_owned_epoch_point", cancellationToken);

        // Act
        await host.RollbackToSavepointAsync("host_owned_epoch_point", cancellationToken);
        var afterRollback = authority?.IsRetired;
        await host.ReleaseSavepointAsync("host_owned_epoch_point", cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(afterRollback);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .IsRetired);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
