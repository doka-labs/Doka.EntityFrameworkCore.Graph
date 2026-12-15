namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains actual canonical observations until their real child has completed or failed.</summary>
    [Theory]
    [MemberData(nameof(CanonicalTransferCases))]
    public async Task AttachCanonicalParent_CanonicalParent_TransferOwnsObservedPageOrEofUntilChildRelease(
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
        await SeedAsync(context, schedule is not "eof", cancellationToken);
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
        using var parent = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var parentPage = await parent.ReadAsync(2, cancellationToken);
        var parentCount = parentPage?.Count ?? 0;
        using var child = maintenance.OpenSource(dependent);
        using var canceled = new CancellationTokenSource();
        MySqlGraphWriteProtection.CurrentPage? childPage = null;

        // Act
        child.AttachCanonicalParent(parent);
        var independentAdvance =
            await Record.ExceptionAsync(async () => _ = await parent.ReadAsync(1, cancellationToken));

        var independentDispose = Record.Exception(parent.Dispose);

        if (schedule is "fault")
        {
            await canceled.CancelAsync();
        }

        var failure = await Record.ExceptionAsync(async () => childPage = await child.ReadAsync(
            1,
            schedule is "fault"
                ? canceled.Token
                : cancellationToken));

        var childCount = childPage?.Count;
        childPage?.Dispose();

        // WHY: The Act phase deliberately closes child before var parentExpired = await Record.ExceptionAsync(async
        // () => and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path
        // owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        child.Dispose();
        var parentExpired = await Record.ExceptionAsync(async () => _ = await parent.ReadAsync(1, cancellationToken));

        var parentPageReleased = parentPage?.IsDisposed ?? true;

        // WHY: Release parent and maintenance before the following parent proof/frame finalization (if (failure is
        // null)); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        parent.Dispose();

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
            schedule is "eof"
                ? 0
                : 1,
            parentCount);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(independentAdvance)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(independentDispose)
                .Reason);

        Assert.IsType<ObjectDisposedException>(parentExpired);
        Assert.True(parentPageReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (schedule is "fault")
        {
            var canceledFailure = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            Assert.Equal(canceled.Token, canceledFailure.CancellationToken);
            Assert.Null(childCount);
            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.True(boundary.MarkerRolledBack);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1, childCount);
            Assert.True(boundary.CompletionValidated);
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Rejects ownership mistakes without stealing an unowned observation or creating a cleanup cycle.
    /// </summary>
    [Theory]
    [MemberData(nameof(CanonicalOwnershipRejections))]
    public async Task AttachCanonicalParent_CanonicalParentOwnership_RejectsUnreadDuplicateCycleAndOtherScope(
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
        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            guard,
            cancellationToken);

        using var other = schedule is "scope"
            ? await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                [dependent, principal],
                guard,
                cancellationToken)
            : null;

        var purpose = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!);
        using var parent = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var parentPage = schedule is "unread"
            ? null
            : await parent.ReadAsync(2, cancellationToken);

        var parentCount = parentPage?.Count;
        using var child = schedule is "cycle"
            ? maintenance.OpenCanonicalPrincipal(
                maintenance.CanonicalPrincipal(dependent, dependent.TargetKey!),
                [principal.Key!.Properties[0].Metadata])
            : (other ?? maintenance).OpenSource(dependent);

        using var originalChildPage = schedule is "cycle"
            ? await child.ReadAsync(2, cancellationToken)
            : null;

        using var duplicate = schedule is "duplicate"
            ? maintenance.OpenSource(dependent)
            : null;

        var childCount = originalChildPage?.Count;
        Exception? parentExpired = null;
        int? retainedParentCount = null;

        // Act
        var failure = Record.Exception(() =>
        {
            if (schedule is "duplicate")
            {
                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                child.AttachCanonicalParent(

                    // WHY: Record.Exception reads parent synchronously, before any captured owner is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    parent);

                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                (duplicate ?? throw new InvalidOperationException("The actual duplicate child is absent."))

                    // WHY: Record.Exception checks the parent topology synchronously before any captured owner is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .AttachCanonicalParent(parent);
            }
            else if (schedule is "cycle")
            {
                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                child.AttachCanonicalParent(

                    // WHY: Record.Exception reads parent synchronously, before any captured owner is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    parent);

                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                parent.AttachCanonicalParent(

                    // WHY: Record.Exception reads child synchronously, before any captured owner is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    child);
            }
            else
            {
                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                child.AttachCanonicalParent(

                    // WHY: Record.Exception reads parent synchronously, before any captured owner is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    parent);
            }
        });

        if (schedule is not "cycle")
        {
            using var page = await child.ReadAsync(1, cancellationToken);
            childCount = page?.Count;
        }

        // WHY: The explicit release of child and duplicate creates the expired/released-owner state tested by the
        // following operation (if (schedule is "duplicate" or "cycle")); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        child.Dispose();

        // WHY: Releasing the duplicate creates the released-owner state that the next operation tests.
        // ReSharper disable once DisposeOnUsingVariable
        duplicate?.Dispose();

        if (schedule is "duplicate" or "cycle")
        {
            parentExpired = await Record.ExceptionAsync(async () => _ = await parent.ReadAsync(1, cancellationToken));
        }
        else if (parentPage is not null)
        {
            parentPage.RequireRow(maintenance, parentPage[0]);
            retainedParentCount = parentPage.Count;
        }
        else
        {
            using var retained = await parent.ReadAsync(2, cancellationToken);
            retainedParentCount = retained?.Count;
        }

        // WHY: Release parentPage, parent, other and maintenance before the following parent proof/frame finalization
        // (guard.SealSourceBefore();); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        parentPage?.Dispose();

        // WHY: The parent is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        parent.Dispose();

        // WHY: The other owner is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        other?.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);
        guard.Complete(frame);

        // WHY: The explicit release of guard and frame creates the expired/released-owner state tested by the
        // following operation (Assert.Equal(); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Closing the frame creates the released-owner state that the next assertion tests.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            schedule is "unread"
                ? null
                : 1,
            parentCount);

        Assert.Equal(1, childCount);
        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.CompletionValidated);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (schedule is "duplicate" or "cycle")
        {
            Assert.IsType<ObjectDisposedException>(parentExpired);
        }
        else
        {
            Assert.Equal(1, retainedParentCount);
        }
    }
}
