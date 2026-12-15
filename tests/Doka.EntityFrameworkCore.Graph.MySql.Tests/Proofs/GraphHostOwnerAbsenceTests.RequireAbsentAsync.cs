namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Rejects a different real scope from borrowing the original missing-owner locks.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RequireAbsentAsync_AnotherNativeFrame_CannotBorrowAnExistingAbsenceReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, Request(binding), cancellationToken)
            ?? throw new InvalidOperationException("The actual owner must be absent.");

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var otherBinding = GraphBinding.Create(otherContext, typeof(AbsenceGraph));
        var otherExecution = new GraphExecutionScope(
            otherBinding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var other = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        other.BindHostDefinitions([otherBinding]);

        // Act
        var rejected =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(other, cancellationToken));

        await receipt.RequireAbsentAsync(frame, cancellationToken);

        // WHY: Release receipt before the following parent proof/frame finalization (await
        // other.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await other.CompleteAsync(cancellationToken);

        // WHY: Release other before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await other.DisposeAsync();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.IsType<InvalidOperationException>(rejected); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Null(otherBoundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(otherBoundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
