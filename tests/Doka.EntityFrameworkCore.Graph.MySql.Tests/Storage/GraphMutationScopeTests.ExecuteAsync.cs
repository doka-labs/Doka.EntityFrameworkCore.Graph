namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ANativeSecondCommandFault_RollsBackTheUnitAndPreservesTheHostSentinel(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        // Act
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (1,999)",
            null,
            cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);
        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        await host.CommitAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var committed = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.True(active);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(restored, committed);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task ExecuteAsync_Compensation_IgnoresTheExpiredForwardClockOrCanceledOperationToken(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
        var interruption = new AfterMutation(
            cancel
                ? operation.Cancel
                : clock.Expire);

        await using var context = database.CreateContext(interceptor: interruption);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) };
        var execution =
            new GraphExecutionScope(options, clock, observations: null, cancellationToken: operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            InsertOriginal,
            null,
            cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (var restored = await ReadRelationAsync(context, cancellationToken);); automatic scope cleanup
        // occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.True(interruption.Triggered);

        if (cancel)
        {
            Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(primary);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
