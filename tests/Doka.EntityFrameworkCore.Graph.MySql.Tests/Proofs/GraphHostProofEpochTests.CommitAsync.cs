namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(CompletionModes))]
    public async Task CommitAsync_WholeHostCompletion_IsRejectedBeforeIoWhileTheFrameRemainsLive(
        string target,
        bool commit,
        bool asynchronous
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
        var connection = context.Database.GetDbConnection();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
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

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (asynchronous)
            {
                if (commit)
                {
                    await host.CommitAsync(cancellationToken);
                }
                else
                {
                    await host.RollbackAsync(cancellationToken);
                }
            }
            else if (commit)
            {
                // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                host.Commit();
            }
            else
            {
                // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                host.Rollback();
            }
        });

        await frame.CompensateAsync(error!, CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before var stillActive = facts.FinalTransactionActive; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var stillActive = facts.FinalTransactionActive;
        await host.RollbackAsync(cancellationToken);

        // Assert
        var primary = Assert.IsType<GraphQueryException>(error);
        Assert.Equal(GraphQueryFailureReason.SessionChanged, primary.Reason);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(stillActive);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .IsRetired);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
