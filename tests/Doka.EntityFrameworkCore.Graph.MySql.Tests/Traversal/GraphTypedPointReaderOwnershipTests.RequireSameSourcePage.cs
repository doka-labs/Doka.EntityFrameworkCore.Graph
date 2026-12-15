namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rechecks exact source-row owners after genuine native callbacks.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task RequireSameSourcePage_SourceRowDependencies_RequireTheExactBorrowedPageBindingAndFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var fault = new SourceDependencyFault();
        await using var context = database.CreateContext(interceptor: fault);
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
        using var page = await current.ReadAsync(2, cancellationToken)
            ?? throw new InvalidOperationException("The genuine source-dependency page is missing.");

        using var otherCurrent = features.Open(source);
        using var otherPage = await otherCurrent.ReadAsync(2, cancellationToken)
            ?? throw new InvalidOperationException("The independent genuine source-dependency page is missing.");

        await using var otherContext = database.CreateContext();
        await using var otherTransaction = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherBinding = GraphBinding.Create(otherContext, typeof(TypedReaderLongGraph));
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        var equivalentBinding = GraphBinding.Create(context, typeof(TypedReaderLongGraph));
        var inputs = MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page.NativePage, 0);
        var next = MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page.NativePage, 1);
        var foreignPage = MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, otherPage.NativePage, 0);

        // WHY: A captured locator keeps the parameterized query shape used by this source-page identity control.
        // ReSharper disable once ConvertToConstant.Local
        var firstLocator = 1L;
        var selected = context
            .Set<TypedReaderLongEdge>()
            .Where(value => value.Storage == firstLocator)
            .Select(value => value.Id);

        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.Equal(2, page.Count);
        long? observed;

        // Act
        inputs.RequireSameSourcePage(next);
        inputs.Dependency.RequireCurrent(frame, binding.Descriptor);
        var wrongRow = Record.Exception(() =>

            // WHY: Record.Exception completes this dependency check before the captured frame and any captured page are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            MySqlGraphNativeReadDependency.ObserveSourceRow(
                frame,
                binding,

                // WHY: Record.Exception reads the native page synchronously, before the frame and page are disposed.
                // ReSharper disable once AccessToDisposedClosure
                page.NativePage,
                2));

        var wrongPage = Record.Exception(() => inputs.RequireSameSourcePage(foreignPage));

        // WHY: Record.Exception completes this dependency check before the captured frame and any captured page are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var wrongFrame = Record.Exception(() => inputs.Dependency.RequireCurrent(otherFrame, otherBinding.Descriptor));
        var unadmittedBinding = Record.Exception(() =>

            // WHY: Record.Exception completes this dependency check before the captured frame and any captured page are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            MySqlGraphNativeReadDependency.ObserveSourceRow(
                frame,
                equivalentBinding,

                // WHY: Record.Exception reads the native page synchronously, before the frame and page are disposed.
                // ReSharper disable once AccessToDisposedClosure
                page.NativePage,
                0));

        using (var processing = frame.BeginNativeScalarObservation(cancellationToken))
        using (var rows = await MySqlGraphRows<long>.ReadDependencyAsync(
            selected,
            execution,
            1,
            dependency: inputs.Dependency,
            actualObservation: processing,
            cancellationToken: cancellationToken))
        {
            observed = rows![0];
        }

        fault.OnRead = page.Dispose;
        var releasedDuringRead = await Record.ExceptionAsync(async () =>
        {
            using var processing = frame.BeginNativeScalarObservation(cancellationToken);
            using var rows = await MySqlGraphRows<long>.ReadDependencyAsync(
                selected,
                execution,
                1,
                dependency: inputs.Dependency,
                actualObservation: processing,
                cancellationToken: cancellationToken);
        });

        // WHY: Record.Exception completes this dependency check before the captured frame and any captured page are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var released = Record.Exception(() => inputs.Dependency.RequireCurrent(frame, binding.Descriptor));

        // WHY: Release the typed page and source views before native frame finalization and
        // host-reuse/retained-ledger assertions.
        // ReSharper disable once DisposeOnUsingVariable
        otherPage.Dispose();

        // WHY: The other current view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        otherCurrent.Dispose();

        // WHY: The current view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The feature view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompensateAsync(
            releasedDuringRead
            ?? new InvalidOperationException("The actual borrowed page release unexpectedly escaped its guard."),
            CancellationToken.None);

        // WHY: Close the completed or compensated native frame before the SELECT1 host-reuse probe and
        // retained-resource assertions.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await otherFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed or compensated native frame before the SELECT1 host-reuse probe and
        // retained-resource assertions.
        // ReSharper disable once DisposeOnUsingVariable
        await otherFrame.DisposeAsync();
        var live = await ScalarAsync(context, cancellationToken);

        // Assert
        Assert.Equal(11L, observed);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongRow)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongPage)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongFrame)
                .Reason);

        Assert.IsType<InvalidOperationException>(unadmittedBinding);
        Assert.IsType<ObjectDisposedException>(releasedDuringRead);
        Assert.IsType<ObjectDisposedException>(released);
        Assert.Equal(1, fault.ExecutedCount);
        Assert.True(fault.Reader!.IsClosed);
        Assert.True(boundary.GatesReleased);
        Assert.True(otherBoundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(1, live);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
