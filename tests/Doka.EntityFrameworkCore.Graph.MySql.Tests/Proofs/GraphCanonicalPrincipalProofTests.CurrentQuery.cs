namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    /// <summary>Closes the unobserved canonical query export instead of hiding its original execution route.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CurrentQuery_GuardedCanonicalSource_CannotExportAnUnobservedQuery(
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

        var purpose = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!);
        using var current = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var observation = database.Probe.Observe();
        var before = database.Probe.Commands.Count;

        // Act
        var failure = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = current.CurrentQuery();
        });

        var after = database.Probe.Commands.Count;

        // WHY: Release current and maintenance before the following parent proof/frame finalization
        // (guard.SealSourceBefore();); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);
        guard.Complete(frame);

        // WHY: The Act phase deliberately closes guard and frame before Assert.Equal( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(before, after);
        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.CompletionValidated);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
