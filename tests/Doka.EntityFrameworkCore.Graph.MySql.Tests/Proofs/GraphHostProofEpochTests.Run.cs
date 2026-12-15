namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Run_CompletionRejectionBetweenChildValidationAndPublication_PreventsTheLoan(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var deadline = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ModelReadBarrierContext>();
        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        await using var child = new ModelReadBarrierContext(options.Options);
        database.TrackContext(child);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var childHost = await child.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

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
        using var membership = authority.Join(frame.Lease, GraphContextRental.Capture(child, child.Model));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        child.BeforeModelRead = () =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                reached.TrySetResult();
                released
                    .Task

                    // WHY: The model-read barrier is released and its worker joined before the captured owners are
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .WaitAsync(deadline.Token)
                    .GetAwaiter()
                    .GetResult();
            }
        };

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        Exception? completion;

        // WHY: Arrange declares loanFailure so the sections stay separate; Act assigns it and Assert reads it.
        // ReSharper disable once JoinDeclarationAndInitializer
        Exception? loanFailure;

        // Act
        var pending = Task.Run(
            () => Record.Exception(() =>
            {
                // WHY: The model-read barrier is released and its worker joined before the captured owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                using var loan = frame.NativeFrame!.BeginEfChild(

                    // WHY: The worker is released and joined before this membership loan is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    membership);
            }),
            deadline.Token);

        try
        {
            await reached.Task.WaitAsync(deadline.Token);
            completion = await Record.ExceptionAsync(() => host.CommitAsync(cancellationToken));
        }
        finally
        {
            released.TrySetResult();
        }

        loanFailure = await pending.WaitAsync(deadline.Token);
        child.BeforeModelRead = null;
        await frame.CompensateAsync(
            completion ?? new InvalidOperationException("Completion unexpectedly succeeded."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(completion);
        Assert.Same(completion, loanFailure);
        Assert.Same(completion, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
