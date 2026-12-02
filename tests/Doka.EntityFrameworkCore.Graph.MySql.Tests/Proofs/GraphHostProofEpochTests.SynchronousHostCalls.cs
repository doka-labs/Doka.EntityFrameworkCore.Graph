namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    /// <summary>A synchronous Host commit outside a Graph operation completes the transaction and retires its epoch.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Commit_SynchronousHostCommit_RetiresTheEpoch(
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
        var before = authority?.IsRetired;

        // Act
        // WHY: The synchronous Host call reaches the synchronous transaction-completion callbacks.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        host.Commit();

        // Assert
        Assert.False(before);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .IsRetired);

        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A synchronous Host savepoint rollback taints the epoch like its asynchronous counterpart.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackToSavepoint_SynchronousHostSavepointRollback_TaintsTheEpoch(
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
        await host.CreateSavepointAsync("host_owned_sync_point", cancellationToken);
        var before = authority?.IsRetired;

        // Act
        // WHY: The synchronous Host call reaches the synchronous savepoint callback.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        host.RollbackToSavepoint("host_owned_sync_point");
        var afterRollback = authority?.IsRetired;
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.False(before);
        Assert.True(afterRollback);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// A raw native transaction attached synchronously stays an unknown birth for Graph, like the asynchronous
    /// attachment.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UseTransaction_SynchronousRawNativeAttachment_StaysUnknown(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(cancellationToken);

        // Act
        // WHY: The synchronous Host call reaches the synchronous transaction-used callback.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        await using var attached = context.Database.UseTransaction(native);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await attached!.RollbackAsync(cancellationToken);

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.False(actual.ObservedEfBirth);
        Assert.True(actual.IsRetired);
        Assert.Same(native, actual.Transaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
