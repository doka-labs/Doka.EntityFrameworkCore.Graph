namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ReaderModes))]
    public async Task ObserveGraphDispatch_ARejectedTransferredReader_IsDisposedOnceBeforeTheOriginalFailureEscapes(
        string target,
        string mode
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

        using var interceptor = new SuppressingHostReader(mode);
        await using var context = CreateContext(database, interceptor);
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

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (mode is "sync")
            {
                using var dispatch = authority.ObserveGraphDispatch(frame.Lease, false);
                var (command, values) = MySqlGraphCommand.Create(frame.Lease, SuppressingHostReader.Trigger);

                // WHY: The sync profile must transfer and reject the actual synchronous Host reader.
                // WHY: This explicit sync profile must retain synchronous reader cleanup and fault transfer.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                // ReSharper disable once UseAwaitUsing
                using var unexpected = command.ExecuteReader(values);
            }
            else
            {
                await using var unexpected = await MySqlGraphCommand.ReadAsync(
                    frame.Lease,
                    execution,
                    SuppressingHostReader.Trigger,
                    null,
                    cancellationToken);
            }
        });

        var transferred = interceptor.Transferred;
        var attemptsBeforeTestCleanup = transferred?.DisposeAttempts;
        var closedBeforeTestCleanup = transferred?.IsClosed;

        if (transferred is { IsClosed: false })
        {
            try
            {
                // WHY: The test owns this leaked synchronous reader and must observe its exact synchronous cleanup
                // failure.
                // ReSharper disable once MethodHasAsyncOverload
                transferred.Dispose();
            }
            catch (Exception cleanup) when (ReferenceEquals(cleanup, transferred.CleanupFailure))
            {
                // WHY: Snapshot the old production leak first; only the test then owns this known
                // injected disposal failure while recovering its genuine native reader for fixture cleanup.
            }
        }

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The transferred reader was returned."),
            CancellationToken.None);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.IsType<GraphQueryException>(error);
        Assert.Equal(1, attemptsBeforeTestCleanup);
        Assert.True(closedBeforeTestCleanup);
        Assert.Same(error, facts.PrimaryFailure);
        var cleanupFailure = Assert.Single(facts.CleanupFailures);
        Assert.Same(
            Assert.IsType<TransferredReader>(transferred)
                .CleanupFailure,
            cleanupFailure);

        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(error));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
