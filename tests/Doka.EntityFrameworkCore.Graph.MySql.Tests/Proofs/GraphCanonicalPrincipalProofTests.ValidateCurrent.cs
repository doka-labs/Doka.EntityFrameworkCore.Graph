namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    /// <summary>
    /// Rejects a genuine different frame without borrowing its transaction or replacing the original B.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ValidateCurrent_CanonicalSubcap_RejectsAnotherNativeFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, true, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(CanonicalGraph));
        var execution = Execution(binding, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(Requests(binding), cancellationToken);
        var dependent = Edge(binding);
        var principal = Node(binding);
        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            guard,
            cancellationToken);

        var proof = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!)
                .Proof
            ?? throw new InvalidOperationException("The real Host proof is absent.");

        await using var foreign = database.CreateContext();
        await using var foreignHost = await foreign.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var foreignBinding = GraphBinding.Create(foreign, typeof(CanonicalGraph));
        var foreignExecution = Execution(foreignBinding, cancellationToken);
        var foreignBoundary = new MySqlGraphMutationBoundary();
        await using var foreignFrame = await MySqlGraphMutationScope.OpenAsync(
            foreignBinding,
            foreignExecution,
            foreignBoundary,
            cancellationToken);

        // Act
        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => proof.ValidateCurrent(foreignFrame, principal));

        // WHY: Release maintenance before the following parent proof/frame finalization (guard.SealSourceBefore(););
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);
        guard.Complete(frame);

        // WHY: Release guard and frame before the following parent proof/frame finalization (await
        // foreignFrame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: The frame is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await foreignFrame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes foreignFrame before
        // Assert.IsType<InvalidOperationException>(failure); and the subsequent native-state/cleanup assertions; the
        // using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await foreignFrame.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(foreignBoundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, foreignExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
