namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    /// <summary>Balances only the reader's extra EF reference after a no-N creation rejection.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RecordPossibleEffect_RejectedNoProofReaderCreation_RetainsOnlyTheOriginalHostOpenReference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var foreign = database.CreateContext();
        await foreign.Database.OpenConnectionAsync(cancellationToken);
        var callback = new RedirectCommand("initialized", foreign.Database.GetDbConnection());
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(scope, cancellationToken);
        var native = scope.Lease.NativeConnection;
        var transaction = scope.Lease.NativeTransaction;
        callback.Armed = true;

        // Act
        boundary.RecordPossibleEffect();
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphCommand.ReadAsync(
                scope.Lease,
                execution,
                TargetSql,
                null,
                cancellationToken);
        });

        var primary = failure ?? throw new InvalidOperationException("The foreign reader command was not rejected.");
        var noAuthority = scope.Lease.HostProofAuthority is null;
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var hostStillOpen = native.State; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var hostStillOpen = native.State;
        var sameTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction?.GetDbTransaction());
        var untouched = await ScalarAsync(
            foreign,
            "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);
        var afterHostRollback = native.State;

        // WHY: Snapshot the actual reference lifetime first. If this regression fails, the test
        // still releases a leaked EF reference before the isolated database fixture is disposed.
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(primary)
                .Reason);

        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.True(callback.Triggered);
        Assert.Equal(1, callback.ReplacementDisposals);
        Assert.True(noAuthority);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Equal(1, untouched);
        Assert.Equal(ConnectionState.Open, hostStillOpen);
        Assert.True(sameTransaction);
        Assert.Equal(ConnectionState.Closed, afterHostRollback);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
