namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates protected canonical Host principals from filtered Graph participation.</summary>
public sealed class GraphCanonicalPrincipalProofTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphCanonicalPrincipalProofTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets true Host visibility and genuine EF-global-filter exclusion on each selected server.</summary>
    public static TheoryData<string, bool> VisibilityCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, true);
                result.Add(targets[index].Alias, false);
            }

            return result;
        }
    }

    /// <summary>Gets actual ordinary-header loss and current-predecessor advancement schedules.</summary>
    public static TheoryData<string, string> StaleCases => Cases("header", "predecessor");

    /// <summary>Gets another genuine WP owner and a different declared key as invalid borrowers.</summary>
    public static TheoryData<string, string> InvalidCases => Cases("owner", "endpoint");

    /// <summary>Gets retained-header control and real header-loss schedules for a zero-valued scalar query.</summary>
    public static TheoryData<string, bool> ScalarHeaderCases => VisibilityCases;

    /// <summary>Gets observed page, observed EOF and actual canceled-child ownership transfers.</summary>
    public static TheoryData<string, string> CanonicalTransferCases => ParentCases("page", "eof", "fault");

    /// <summary>Gets unobserved, duplicate, cyclic and different-scope parent ownership attempts.</summary>
    public static TheoryData<string, string> CanonicalOwnershipRejections => ParentCases(
        "unread",
        "duplicate",
        "cycle",
        "scope");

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
        var independentAdvance = await Record.ExceptionAsync(async () =>
            _ = await parent.ReadAsync(1, cancellationToken));

        var independentDispose = Record.Exception(parent.Dispose);

        if (schedule is "fault")
        {
            await canceled.CancelAsync();
        }

        var failure = await Record.ExceptionAsync(async () =>
            childPage = await child.ReadAsync(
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
        var parentExpired = await Record.ExceptionAsync(async () =>
            _ = await parent.ReadAsync(1, cancellationToken));

        var parentPageReleased = parentPage?.IsDisposed ?? true;

        // WHY: Release parent and maintenance before the following parent proof/frame finalization (if (failure is
        // null)); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        parent.Dispose();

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

                    // ReSharper disable once AccessToDisposedClosure
                    parent);

                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                parent.AttachCanonicalParent(

                    // ReSharper disable once AccessToDisposedClosure
                    child);
            }
            else
            {
                // WHY: Record.Exception checks the parent topology synchronously before any captured owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                child.AttachCanonicalParent(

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

        // ReSharper disable once DisposeOnUsingVariable
        duplicate?.Dispose();

        if (schedule is "duplicate" or "cycle")
        {
            parentExpired = await Record.ExceptionAsync(async () =>
                _ = await parent.ReadAsync(1, cancellationToken));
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

        // ReSharper disable once DisposeOnUsingVariable
        parent.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        other?.Dispose();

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
            await ExecuteAsync(
                context,
                "UPDATE `CanonicalOwners` SET `Enabled`=0 WHERE `Id`=7",
                cancellationToken);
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

        // ReSharper disable once DisposeOnUsingVariable
        ownerPage.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        owners.Dispose();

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

    /// <summary>Retains the genuine native-only route without requiring a Host-proof declaration or capture.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_NativeOnlyCanonicalHostPresence_NeedsNoHostProofSubcap(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, proofs: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, true, cancellationToken);
        var hostCount = await context
            .Set<Principal>()
            .CountAsync(
                row => row.Domain == 7 && row.Key == 2,
                cancellationToken);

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

        var dependent = Edge(binding);
        var principal = Node(binding);
        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            null,
            cancellationToken);

        var purpose = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!);
        using var current = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var graph = maintenance.OpenSource(principal);
        using var observation = database.Probe.Observe();

        // Act
        using var page = await current.ReadAsync(2, cancellationToken);
        var count = page?.Count ?? 0;
        using var graphPage = await graph.ReadAsync(2, cancellationToken);
        var graphCount = graphPage?.Count ?? 0;

        // WHY: Release page, graphPage, current, graph and maintenance before the following parent proof/frame
        // finalization (await frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes
        // the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page?.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        graphPage?.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        graph.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, hostCount); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, hostCount);
        Assert.Equal(hostCount, count);
        Assert.Equal(0, graphCount);
        Assert.Empty(binding.Descriptor.HostReadProofs);
        Assert.Null(purpose.Proof);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.CompletionValidated);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Uses original proof unions while preserving canonical Host visibility independently of Graph.</summary>
    [Theory]
    [MemberData(nameof(VisibilityCases))]
    public async Task ReadAsync_CanonicalHostPresence_RetainsOriginalHeadersWithoutGraphWhereSource(
        string target,
        bool visible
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
        await SeedAsync(context, visible, cancellationToken);
        var hostCount = await context
            .Set<Principal>()
            .CountAsync(
                row => row.Domain == 7 && row.Key == 2,
                cancellationToken);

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
        var proof = purpose.Proof ?? throw new InvalidOperationException("The real Host proof is absent.");
        using var current = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var graph = maintenance.OpenSource(principal);
        using var observation = database.Probe.Observe();

        // Act
        using var page = await current.ReadAsync(2, cancellationToken);
        var count = page?.Count ?? 0;
        using var graphPage = await graph.ReadAsync(2, cancellationToken);
        var graphCount = graphPage?.Count ?? 0;
        var headers = proof.Observations.Count;
        var retained = guard
            .Observations
            .Select(item => item.Baseline)
            .ToArray();

        // WHY: Release page, graphPage, current, graph and maintenance before the following parent proof/frame
        // finalization (guard.SealSourceBefore();); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page?.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        graphPage?.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        graph.Dispose();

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

        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            visible
                ? 1
                : 0,
            hostCount);

        Assert.Equal(hostCount, count);
        Assert.Equal(0, graphCount);
        Assert.Equal(2, headers);
        Assert.Equal(original.Length, retained.Length);

        for (var index = 0; index < original.Length; index++)
        {
            Assert.Same(original[index], retained[index]);
        }

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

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
        var failure = await Record.ExceptionAsync(async () =>
            escaped = await current.ReadAsync(2, cancellationToken));

        escaped?.Dispose();

        // WHY: Release current and maintenance before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The stale canonical proof was accepted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes guard and frame before var restored = await ScalarAsync( and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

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

    private static TheoryData<string, string> Cases(
        string first,
        string second
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            result.Add(targets[index].Alias, first);
            result.Add(targets[index].Alias, second);
        }

        return result;
    }

    private static TheoryData<string, string> ParentCases(
        params string[] schedules
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var target = 0; target < targets.Count; target++)
        {
            foreach (var scheduleValue in schedules)
            {
                result.Add(targets[target].Alias, scheduleValue);
            }
        }

        return result;
    }

    private static GraphExecutionScope Execution(
        GraphBinding binding,
        CancellationToken cancellationToken
    ) => new(binding.QueryOptions with { MaxRetainedSearchStates = 2048 }, cancellationToken);

    private static GraphSourceDescriptor Node(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source =>
        source.Kind is GraphSourceKind.HostNode);

    private static GraphSourceDescriptor Edge(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source =>
        source.Kind is GraphSourceKind.Edge);

    private static MySqlGraphHostDomainProtection.DomainRequest[] Requests(
        GraphBinding binding
    ) => binding
        .Descriptor
        .HostReadProofs
        .Select(proof =>
            new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), []))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static async Task SeedAsync(
        DbContext context,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await ExecuteAsync(
            context,
            """INSERT INTO `CanonicalOwners` (`Id`,`Revision`,`Incarnation`,`Enabled`) VALUES (7,1,101,1)""",
            cancellationToken);

        await ExecuteAsync(
            context,
            $$"""
            INSERT INTO `CanonicalPrincipals` (`StorageId`,`Domain`,`Key`,`Alternate`,`Visible`)
            VALUES (101,7,2,10,{{(visible
                ? "1"
                : "0")}})
            """,
            cancellationToken);

        await ExecuteAsync(
            context,
            """
            INSERT INTO `CanonicalRelationships` (`Id`,`Domain`,`FromAlternate`,`ToAlternate`)
            VALUES (501,7,10,10)
            """,
            cancellationToken);
    }

    private static async Task ExecuteAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(cancellationToken);

        if (value is null or DBNull)
        {
            throw new InvalidOperationException("The real native scalar observation is absent.");
        }

        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static void Configure(
        ModelBuilder model
    ) => Configure(model, proofs: true);

    private static void Configure(
        ModelBuilder model,
        bool proofs
    )
    {
        model
            .Entity<Owner>()
            .ToTable("CanonicalOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .HasQueryFilter(row => row.Enabled);

        model
            .Entity<Principal>()
            .ToTable("CanonicalPrincipals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Principal>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Principal>()
            .HasAlternateKey(row => new
            {
                row.Domain,
                row.Alternate,
            });

        model
            .Entity<Principal>()
            .HasQueryFilter(row => row.Visible);

        model
            .Entity<Relationship>()
            .ToTable("CanonicalRelationships")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Relationship>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Relationship>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Domain,
                row.FromAlternate,
            })
            .HasPrincipalKey(row => new
            {
                row.Domain,
                row.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<Relationship>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Domain,
                row.ToAlternate,
            })
            .HasPrincipalKey(row => new
            {
                row.Domain,
                row.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<CanonicalGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Principal>(node => node
                .HasGraphKey(row => row.Domain)
                .HasNodeKey(row => row.Key)
                .WhereSource(row => row.Key != 2));

            graph.Edges<Relationship>(edge => edge
                .HasGraphKey(row => row.Domain)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (proofs)
            {
                graph.HasHostReadProof<long>(
                    "nodes",
                    proof => proof
                        .FromInstance<Owner>()
                        .HostNodes<Principal>());

                graph.HasHostReadProof<long>(
                    "edges",
                    proof => proof
                        .FromInstance<Owner>()
                        .Edges<Relationship>());
            }
        });
    }

    /// <summary>Uses alternate Host references whose canonical keys require actual principal navigation.</summary>
    public sealed class CanonicalGraph : GraphAccess<long, long>;

    /// <summary>Owns genuine Host version and lifetime components for the explicit source proofs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-owned version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the Host-owned lifetime token.</summary>
        public long Incarnation { get; set; }

        /// <summary>Gets or sets actual ordinary EF visibility of the proof owner.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Separates physical, canonical and alternate identities from actual EF visibility.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : INativeHostEntity
    {
        /// <summary>Gets or sets the actual complete physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long Domain { get; set; }

        /// <summary>Gets or sets the canonical Graph node key.</summary>
        public long Key { get; set; }

        /// <summary>Gets or sets the actual Host navigation key.</summary>
        public long Alternate { get; set; }

        /// <summary>Gets or sets actual EF global-filter visibility.</summary>
        public bool Visible { get; set; }
    }

    /// <summary>Uses complete graph-scoped Host FK tuples to reach the canonical node values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Relationship : INativeHostEntity
    {
        /// <summary>Gets or sets the physical row identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Domain { get; set; }

        /// <summary>Gets or sets the source Host alternate key.</summary>
        public long FromAlternate { get; set; }

        /// <summary>Gets or sets the target Host alternate key.</summary>
        public long ToAlternate { get; set; }

        /// <summary>Gets or sets the actual source navigation.</summary>
        public required Principal From { get; set; }

        /// <summary>Gets or sets the actual target navigation.</summary>
        public required Principal To { get; set; }
    }
}
