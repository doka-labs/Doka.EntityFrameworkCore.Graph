namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps detached native positions tied to their genuine current cursor after page release.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task RequireCurrent_DetachedNativeOperands_BorrowTheExactCurrentViewUntilItsRootIsReleased(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        await using var context = database.CreateContext();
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
        var otherSource = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Node);
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine current-view page is missing.");

        var root = page.Root;
        var native = page.NativePage;
        var view = native.CurrentView
            ?? throw new InvalidOperationException("The native current page lost its genuine cursor view.");

        var property = source.Metadata.FindProperty(nameof(TypedReaderLongEdge.Storage))!;
        var detached = native
            .ProviderOperand(0, property)
            .Snapshot(frame);

        await using var bindingCommand = new MySqlCommand();
        using var observation = database.Probe.Observe();

        // Act
        view.RequireCurrent(frame, binding.Descriptor, source);

        // WHY: Record.Exception completes this revoked-view check while the captured frame remains owned.
        // ReSharper disable once AccessToDisposedClosure
        var wrongSource = Record.Exception(() => view.RequireCurrent(frame, binding.Descriptor, otherSource));

        // WHY: Release the page before proving the detached operand witness survives, then explicitly revoke its
        // owning root.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();
        detached.RequireCurrent(frame);
        var retained = MySqlGraphCommand.BindNativeParameter(bindingCommand, detached.Parameter(property, "retained"));
        root.Dispose();

        // WHY: Record.Exception completes this revoked-view check while the captured frame remains owned.
        // ReSharper disable once AccessToDisposedClosure
        var releasedView = Record.Exception(() => view.RequireCurrent(frame, binding.Descriptor, source));

        // WHY: Record.Exception completes this revoked-view check while the captured frame remains owned.
        // ReSharper disable once AccessToDisposedClosure
        var releasedOperand = Record.Exception(() => detached.RequireCurrent(frame));

        // WHY: Release the typed page and source views before native frame finalization and
        // host-reuse/retained-ledger assertions.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The feature view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed or compensated native frame before the SELECT1 host-reuse probe and
        // retained-resource assertions.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var live = await ScalarAsync(context, cancellationToken);

        // Assert
        Assert.Equal(1L, Assert.IsType<long>(retained.Value));
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongSource)
                .Reason);

        Assert.IsType<ObjectDisposedException>(releasedView);
        Assert.IsType<ObjectDisposedException>(releasedOperand);
        Assert.Equal(1, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
