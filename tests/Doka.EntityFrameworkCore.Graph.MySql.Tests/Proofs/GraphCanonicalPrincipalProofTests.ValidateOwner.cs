namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects another actual WP owner or a key outside the dependent's declared endpoints.</summary>
    [Theory]
    [MemberData(nameof(InvalidCases))]
    public async Task ValidateOwner_CanonicalSubcap_RejectsAnotherOwnerOrEndpoint(
        string target,
        string schedule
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
        using var first = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            guard,
            cancellationToken);

        using var second = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            guard,
            cancellationToken);

        var proof = first.CanonicalPrincipal(dependent, dependent.SourceKey!)
                .Proof
            ?? throw new InvalidOperationException("The real Host proof is absent.");

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (schedule is "owner")
            {
                proof.ValidateOwner(second.Protection);
            }
            else
            {
                _ = await guard.OpenCanonicalPrincipalProofAsync(
                    first.Protection,
                    dependent,
                    principal.Key!,
                    principal,
                    cancellationToken);
            }
        });

        // WHY: Release first and second before the following parent proof/frame finalization
        // (guard.SealSourceBefore();); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        // WHY: The second owner is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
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

        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.CompletionValidated);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
