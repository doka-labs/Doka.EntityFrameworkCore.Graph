namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageDomainTests
{
    /// <summary>A real duplicate never grants ownership or deletes the preexisting operation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateInstalledAsync_InstalledOperationCollision_PreservesTheOtherActualOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InstalledStageGraph<string>));
        var layout = Layout(binding);
        var storage = binding.Descriptor.Workset.InstalledObserved(layout);
        var operationId = Guid.NewGuid();
        await SeedOwnerAsync(context, storage, operationId, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var pending = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
            frame,
            binding,
            storage,
            operationId,
            cancellationToken);

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                frame,
                binding,
                layout,
                source,
                pending,
                cancellationToken);
        });

        var cleanup = await Record.ExceptionAsync(async () => await pending.DisposeAsync());
        var remaining = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The duplicate acquired ownership."),
            cancellationToken);

        // Assert
        AssertDuplicateOwnerRejected(domains, failure, cleanup);

        Assert.Equal(1L, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AssertDuplicateOwnerRejected(
        MySqlGraphNativeColumnFacts.StageDomains? domains,
        Exception? failure,
        Exception? cleanup
    )
    {
        Assert.Null(domains);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Contains(
            Flatten(cleanup),
            error => error is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains genuine completion despite result forgery and never clears uncertain ownership.</summary>
    [Theory]
    [MemberData(nameof(Schedules))]
    public async Task CreateInstalledAsync_InstalledClaimAndCleanup_FollowOriginalNativeReceipts(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = new InvalidOperationException("The controlled owner completion callback failed.");
        var secondary = new InvalidOperationException("The controlled installed row cleanup failed.");
        var fault = new OwnershipFault(mode, primary, secondary);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InstalledStageGraph<string>));
        var layout = Layout(binding);
        var storage = binding.Descriptor.Workset.InstalledObserved(layout);
        fault.Owner = Address(context, storage.Owner);
        fault.Rows = Address(context, storage.Rows);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var operationId = Guid.NewGuid();
        var pending = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
            frame,
            binding,
            storage,
            operationId,
            cancellationToken);

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        fault.Armed = true;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                frame,
                binding,
                layout,
                source,
                pending,
                cancellationToken);
        });

        var beforeCleanup = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        var cleanup = await Record.ExceptionAsync(async () => await pending.DisposeAsync());
        var afterCleanup = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        domains?.Dispose();

        // WHY: Release source and range before the following parent proof/frame finalization (fault.Armed = false;);
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        fault.Armed = false;
        if (failure is not null
            || cleanup is not null)
        {
            await frame.CompensateAsync(failure ?? cleanup!, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        Assert.True(fault.Entered);
        if (mode is "forge-result" or "suppress-owner-delete")
        {
            Assert.Null(failure);
            Assert.NotNull(domains);
            Assert.Equal(1L, beforeCleanup);
        }
        else if (mode is "throw-claim" or "primary-cleanup")
        {
            Assert.Same(primary, failure);
            Assert.Null(domains);
            Assert.Equal(1L, beforeCleanup);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(domains);
            Assert.Equal(0L, beforeCleanup);
        }

        if (mode is "suppress-claim" or "mutate-input")
        {
            Assert.Contains(
                Flatten(cleanup),
                error => error is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                });

            Assert.Equal(0L, afterCleanup);
        }
        else if (mode is "suppress-owner-delete")
        {
            Assert.NotNull(cleanup);
            Assert.Equal(1L, afterCleanup);
        }
        else if (mode is "primary-cleanup")
        {
            Assert.Contains(Flatten(cleanup), error => ReferenceEquals(error, secondary));
            Assert.Equal(0L, afterCleanup);
        }
        else
        {
            Assert.Null(cleanup);
            Assert.Equal(0L, afterCleanup);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
