namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Rejects a lost original ordinary header even when canonical scalar presence is genuinely zero.
    /// </summary>
    [Theory]
    [MemberData(nameof(ScalarHeaderCases))]
    public async Task ExecuteAsync_CanonicalScalarZero_RequiresTheOriginalHeaderDespiteUnchangedNativeP(
        string target,
        bool loseHeader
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
        await SeedAsync(context, false, cancellationToken);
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
        var proof = purpose.Proof ?? throw new InvalidOperationException("The real Host proof is absent.");
        using var principals = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var owners = maintenance.OpenSource(dependent);
        using var ownerPage = await owners.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The original protected owner page is absent.");

        object? actual = null;

        // Act
        if (loseHeader)
        {
            await ExecuteAsync(context, "UPDATE `CanonicalOwners` SET `Enabled`=0 WHERE `Id`=7", cancellationToken);
        }

        var actualRevision = await ScalarAsync(
            context,
            "SELECT `Revision` FROM `CanonicalOwners` WHERE `Id`=7",
            cancellationToken);

        await guard.ValidateCapturedProofsAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(async () =>
        {
            ownerPage.RequireRow(maintenance, ownerPage[0]);

            // WHY: Canonical query export is closed. Only real native pages and observed EOF
            // may supply the count while the original owner remains alive; no test-side B probe.
            long count = 0;

            while (true)
            {
                using var page = await principals.ReadAsync(2, cancellationToken);

                if (page is null)
                {
                    ownerPage.RequireRow(maintenance, ownerPage[0]);
                    actual = count;
                    break;
                }

                count = checked(count + page.Count);
            }
        });

        // WHY: Release principals, ownerPage, owners and maintenance before the following parent proof/frame
        // finalization (if (failure is null)); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        principals.Dispose();

        // WHY: The owner page is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        ownerPage.Dispose();

        // WHY: The owners is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        owners.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();

        if (failure is null)
        {
            guard.SealSourceBefore();
            await guard.VerifyUnchangedAsync(cancellationToken);
            await frame.CompleteAsync(cancellationToken);
            guard.Complete(frame);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes guard and frame before Assert.Equal(1L, actualRevision); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1L, actualRevision);
        Assert.Equal(2, proof.Observations.Count);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (loseHeader)
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Null(actual);
            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.True(boundary.MarkerRolledBack);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(0L, Assert.IsType<long>(actual));
            Assert.True(boundary.CompletionValidated);
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Requires original headers and P even when the actual principal EF population is empty.</summary>
    [Theory]
    [MemberData(nameof(StaleCases))]
    public async Task ExecuteAsync_EmptyCanonicalPopulation_CannotHideLostOriginalHeaderOrPredecessor(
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
        await SeedAsync(context, false, cancellationToken);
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
        var original = guard
            .Observations
            .Select(item => item.Baseline)
            .ToArray();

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
        var sql = schedule is "header"
            ? "UPDATE `CanonicalOwners` SET `Enabled`=0 WHERE `Id`=7"
            : "UPDATE `CanonicalOwners` SET `Revision`=2 WHERE `Id`=7";

        MySqlGraphWriteProtection.CurrentPage? escaped = null;

        // Act
        await ExecuteAsync(context, sql, cancellationToken);
        var failure = await Record.ExceptionAsync(async () => escaped = await current.ReadAsync(2, cancellationToken));

        escaped?.Dispose();

        // WHY: Release current and maintenance before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The stale canonical proof was accepted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes guard and frame before var restored = await ScalarAsync( and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var restored = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `CanonicalOwners` WHERE `Id`=7 AND `Enabled`=1 AND `Revision`=1",
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Null(escaped);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(1L, restored);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(2, original.Length);
    }
}
