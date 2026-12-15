namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Tight finite capacities preserve balanced ownership through failure and successful
    /// acquisition.</summary>
    [Theory]
    [MemberData(nameof(EnvelopeBudgets))]
    public async Task PrepareEnvelopesAsync_HostEnvelopeBudgetBoundaries_BalancePartiallyAcquiredNativeOwners(
        string target,
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        using var plan = GraphHostMutationPlan.Create(context, execution);
        plan.CaptureEntries();
        var binding = GraphBinding.Create(context, typeof(GraphLocalEdgeMutationTests.LocalGraph));
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var baseline = execution.RetainedRecords!.Value;
        var filler = 4096L - baseline - capacity;
        execution.Retain(filler);
        Exception? failure;

        // Act
        using (var transition = new MySqlGraphAdjacencyHostSave(frame, plan, _ => binding))
        {
            failure = await Record.ExceptionAsync(async ()
                => await transition.PrepareEnvelopesAsync(null, cancellationToken));
        }

        var after = execution.RetainedRecords;
        execution.Release(filler);
        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes plan before if (capacity < 6) and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        plan.Dispose();

        // Assert
        if (capacity < 6)
        {
            Assert.IsType<GraphBudgetExceededException>(failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(baseline + filler, after);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(boundary.CleanupFailures);
    }
}
