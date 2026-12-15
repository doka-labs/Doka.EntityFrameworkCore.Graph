namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    /// <summary>Only the rejected replacement command is closed before EF owns the initialized reader path.</summary>
    [Theory]
    [MemberData(nameof(CleanupCases))]
    public async Task CommandInitialized_RejectedInitializedReplacement_KeepsItsExactCleanupAndBalanceReference(
        string target,
        bool mutationCleanup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        var cleanup = new IOException("The rejected replacement command failed cleanup.");
        var replacement = new RejectedCommand(cleanup);
        var callback = new SettlementCallback("completed", "success") { Replacement = replacement };
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var preserving = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(
            context.GetService<IRelationalCommandDiagnosticsLogger>());

        var diagnostics = new MySqlGraphCommandDiagnostics(
            preserving,
            frame.Lease,
            null,
            mutationCleanup
                ? boundary
                : null);

        await using var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = (MySqlTransaction?)frame.Lease.NativeTransaction;
        command.CommandText = ExpectedSql;
        callback.Armed = true;

        // Act
        var failure = Record.Exception(() => diagnostics.CommandInitialized(

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            frame.Lease.Connection,

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            command,
            DbCommandMethod.ExecuteReader,

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            context,
            Guid.NewGuid(),

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            frame.Lease.Connection.ConnectionId,
            DateTimeOffset.UtcNow,
            TimeSpan.Zero,
            CommandSource.Unknown));

        callback.Armed = false;
        var actual = failure ?? throw new InvalidOperationException("The redirected replacement was accepted.");
        var firstBalance = diagnostics.TakeRejectedReaderCreation(actual);
        var secondBalance = diagnostics.TakeRejectedReaderCreation(actual);
        await frame.CompleteAsync(cancellationToken);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.CloseCompleted);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, replacement.DisposeCount);
        Assert.True(firstBalance);
        Assert.False(secondBalance);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.True(boundary.GatesReleased);

        AssertSettlementFailure(mutationCleanup, failure, cleanup, boundary.CleanupFailures);
    }

    private static void AssertSettlementFailure(
        bool mutationCleanup,
        Exception? failure,
        IOException cleanup,
        IReadOnlyList<Exception> cleanupFailures
    )
    {
        if (mutationCleanup)
        {
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            var cleanupFailure = Assert.Single(cleanupFailures);
            Assert.Same(cleanup, cleanupFailure);
        }
        else
        {
            var aggregate = Assert.IsType<AggregateException>(failure);
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(aggregate.InnerExceptions[0])
                    .Reason);

            Assert.Same(cleanup, aggregate.InnerExceptions[1]);
            Assert.Empty(cleanupFailures);
        }
    }
}
