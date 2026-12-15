namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps genuine input lifetimes through scratch callbacks without erasing completed effects.</summary>
    [Theory]
    [MemberData(nameof(WorkspaceInputSchedules))]
    public async Task ExecuteWorkspaceAsync_WorkspaceEffects_BorrowNativeRowsThroughDispatchAndOriginalCleanup(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var name = "WorkspaceInputs_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new WorkspaceInputFault(name, schedule);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` bigint NOT NULL) ENGINE=InnoDB""",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TypedReaderLongGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine scratch-input source page is missing.");

        var inputs = MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page.NativePage, 0);
        var dependency = inputs.Dependency;
        var property = source.Metadata.FindProperty(nameof(TypedReaderLongEdge.Storage))!;
        var parameter = inputs
            .Operand(0)
            .Parameter(property, "value");

        List<int> completions = [];
        fault.Release = page.Dispose;
        fault.Armed = true;
        using var observation = database.Probe.Observe();
        Assert.True(boundary.HasQualifiedRollbackMarker);

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteWorkspaceAsync(
            frame,
            $$"""INSERT INTO `{{name}}` (`Value`) VALUES (@value)""",
            [parameter],
            dependency,
            count =>
            {
                completions.Add(count);

                if (schedule is "completed-release")
                {
                    // WHY: The completed-release schedule intentionally disposes its borrowed page during
                    // callback settlement to qualify revocation behavior.
                    // ReSharper disable once DisposeOnUsingVariable
                    page.Dispose();
                }
            },
            cancellationToken));

        fault.Armed = false;
        var stored = await ReadWorkspaceInputsAsync(context, name, cancellationToken);
        var dropped = await MySqlGraphCommand.ExecuteCleanupAsync(
            frame.Lease,
            $$"""DROP TEMPORARY TABLE `{{name}}`""",
            null,
            cleanupClock.Token);

        // WHY: Release the typed page and source views before native frame finalization and
        // host-reuse/retained-ledger assertions.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: The current view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The feature view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: Close the completed or compensated native frame before the SELECT1 host-reuse probe and
        // retained-resource assertions.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var live = await ScalarAsync(context, cancellationToken);

        // Assert
        var executed = schedule is not ("initialized-release" or "executing-release");
        Assert.Equal(
            executed
                ? s_expectedInt1
                : [],
            completions);

        Assert.Equal(
            executed
                ? (1L, 1L)
                : (0L, 0L),
            stored);

        Assert.Equal(
            executed
                ? 1
                : 0,
            fault.ExecutedCount);

        Assert.Equal(
            schedule is "initialized-release"
                ? 0
                : 1,
            fault.ExecutingCount);

        Assert.Equal(0, dropped);

        if (schedule is "current")
        {
            Assert.Null(failure);
            Assert.Empty(boundary.CleanupFailures);
        }
        else if (schedule is "executed-throw-release")
        {
            Assert.Same(fault.Primary, failure);
            var cleanupFailure = Assert.Single(boundary.CleanupFailures);
            Assert.IsType<ObjectDisposedException>(cleanupFailure);
        }
        else
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }

        Assert.Equal(1, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
