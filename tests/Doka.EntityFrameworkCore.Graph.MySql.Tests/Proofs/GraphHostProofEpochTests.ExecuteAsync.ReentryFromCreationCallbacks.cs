namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ReentryFromCreationCallbacks_IsRejectedWhenExecutionLoggingIsDisabled(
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

        var interceptor = new CreationReenteringHostFault();
        var created = CreateLoggedContext(database, true, false, interceptor);
        await using var provider = created.Provider;
        await using var context = created.Context;
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        facts.RecordPossibleEffect();
        long? originalRows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteAsync(
                frame.Lease,
                execution,
                ReenteringHostFault.GraphInsert,
                null,
                cancellationToken));

        await using (var reader = await MySqlGraphCommand.ReadCleanupAsync(
            frame.Lease,
            "SELECT COUNT(*) FROM `NativeGraphs`",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                originalRows = reader.DbDataReader.GetInt64(0);
            }
        }

        var retired = authority.IsRetired;
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("Creation reentry was ignored."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, originalRows);
        Assert.True(retired);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
