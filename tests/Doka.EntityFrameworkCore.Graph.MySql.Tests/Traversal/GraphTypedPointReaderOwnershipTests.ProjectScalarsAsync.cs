namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reads genuine values while retaining Host cleanup and the first failure's exact identity.</summary>
    [Theory]
    [MemberData(nameof(OwnershipSchedules))]
    public async Task ProjectScalarsAsync_TypedPoints_PreserveNativeDataAndOrderedHostCleanup(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var fault = new ReaderFault(schedule, operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TypedReaderLongGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            operation.Token);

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
            ?? throw new InvalidOperationException("The genuine typed-reader source page is missing.");

        var row = Expression.Parameter(source.Metadata.ClrType, "typedOwnership");
        var identity = GraphRelationalProjection.Property(
            row,
            source.Metadata.FindProperty(nameof(TypedReaderEdge.Id))!);

        Expression[] reads = [identity];

        using (var baseline = await features.ProjectScalarsAsync(page, row, reads, cancellationToken))
        {
            Assert.Equal(11L, baseline[0][0]);
            Assert.Equal(0, baseline[0][1]);
        }

        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        using var observation = database.Probe.Observe();
        fault.Armed = true;
        long? observed = null;
        int? ordinal = null;
        var previousBodyFault = s_bodyFault.Value;
        s_bodyFault.Value = fault;

        if (schedule is "body-close-dispose")
        {
            reads = [Expression.Call(typeof(GraphTypedPointReaderOwnershipTests), nameof(ReadBody), null, identity)];
        }

        // Act
        Exception? failure;

        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var projected = await features.ProjectScalarsAsync(page, row, reads, operation.Token);
                observed = (long)projected[0][0]!;
                ordinal = (int)projected[0][1]!;
            });
        }
        finally
        {
            s_bodyFault.Value = previousBodyFault;
        }

        fault.Armed = false;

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
        Assert.Equal(1, fault.ExecutingCount);
        Assert.Equal(
            schedule is "redirect"
                ? 0
                : 1,
            fault.ExecutedCount);

        Assert.Equal(1, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);

        if (schedule is "original" or "wrapper" or "forged-value" or "forged-ordinal" or "replace")
        {
            Assert.Null(failure);
            Assert.Equal(11L, observed);
            Assert.Equal(0, ordinal);
            Assert.Empty(boundary.CleanupFailures);
        }
        else
        {
            Assert.Null(observed);
            Assert.Null(ordinal);
            AssertFailure(schedule, failure, fault, boundary, operation.Token);
        }

        if (schedule is "redirect")
        {
            Assert.Null(fault.NativeReader);
            Assert.Null(fault.Reader);
        }
        else if (schedule is "suppress")
        {
            Assert.Null(fault.NativeReader);
            var suppressed = Assert.IsType<OwnedReader>(fault.Reader);
            Assert.True(suppressed.IsClosed);
            Assert.Equal(1, suppressed.DisposeCount);
            Assert.Equal(0, suppressed.DataGetterCalls);
        }
        else
        {
            Assert.True(fault.NativeReader!.IsClosed);

            if (schedule is "cancel")
            {
                var rejectedOwner = Assert.IsType<OwnedReader>(fault.Reader);
                Assert.Equal(1, rejectedOwner.DisposeCount);
                Assert.Equal(0, rejectedOwner.DataGetterCalls);
                _output.WriteLine(
                    "Rejected transfer: actual native reader closed; Host disposals="
                    + rejectedOwner.DisposeCount.ToString(CultureInfo.InvariantCulture)
                    + "; close calls="
                    + rejectedOwner.CloseCount.ToString(CultureInfo.InvariantCulture)
                    + "; EF probe registrations="
                    + database.Probe.OpenReaders.ToString(CultureInfo.InvariantCulture));
            }
            else if (schedule is "original")
            {
                Assert.Equal(0, database.Probe.OpenReaders);
                Assert.Same(fault.NativeReader, fault.Reader);
                Assert.Same(fault.NativeReader, fault.ClosingReader);
                Assert.Same(fault.NativeReader, fault.DisposingReader);
            }
            else
            {
                var owner = Assert.IsType<OwnedReader>(fault.Reader);
                Assert.Equal(0, database.Probe.OpenReaders);
                Assert.Same(owner, fault.ClosingReader);
                Assert.Same(owner, fault.DisposingReader);
                Assert.Equal(1, owner.CloseCount);
                Assert.Equal(1, owner.DisposeCount);
                Assert.Equal(0, owner.DataGetterCalls);
            }
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A rejected in-place binary mutation cannot become a later genuine point template.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_RejectedBinaryInputMutation_DoesNotRewriteTheRetainedNativePoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken);
        var fault = new ReaderFault("binary-in-place", operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TypedReaderGraph));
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
        MySqlGraphWriteProtection.CurrentPage? pageOwner;

        try
        {
            pageOwner = await current.ReadAsync(1, cancellationToken);
        }
        catch (Exception premise)
        {
            throw new InvalidOperationException(
                "The genuine binary page premise failed. Original native header: " + fault.NativeHeader,
                premise);
        }

        using var page = pageOwner
            ?? throw new InvalidOperationException("The genuine binary point source page is missing.");

        var row = Expression.Parameter(source.Metadata.ClrType, "binaryTemplate");
        Expression[] reads =
        [
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(TypedReaderEdge.Id))!),
        ];

        using (var baseline = await features.ProjectScalarsAsync(page, row, reads, cancellationToken))
        {
            Assert.Equal(11L, baseline[0][0]);
        }

        var original = page
            .NativePage
            .ProviderOperand(0, source.Metadata.FindProperty(nameof(TypedReaderEdge.Storage))!)
            .Parameter(source.Metadata.FindProperty(nameof(TypedReaderEdge.Storage))!, "original");

        Assert.True(boundary.HasQualifiedRollbackMarker);
        using var observation = database.Probe.Observe();
        fault.Armed = true;
        long? observed = null;

        // Act
        var rejected = await Record.ExceptionAsync(async () =>
        {
            using var projected = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);
        });

        fault.Armed = false;
        var replayFailure = await Record.ExceptionAsync(async () =>
        {
            using var projected = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);
            observed = (long)projected[0][0]!;
        });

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
        await frame.CompensateAsync(
            rejected
            ?? replayFailure
            ?? new InvalidOperationException("The binary mutation unexpectedly escaped its first guard."),
            CancellationToken.None);

        // WHY: Close the completed or compensated native frame before the SELECT1 host-reuse probe and
        // retained-resource assertions.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        await using var command = new MySqlCommand();
        var originalParameterValue = MySqlGraphCommand.BindNativeParameter(command, original)
            .Value;

        // Assert
        Assert.Equal(1, fault.ExecutingCount);
        Assert.Equal(1, fault.MutationCount);
        Assert.True(fault.SameMutableValue);
        Assert.Equal(new byte[] { 1 }, fault.BytesBeforeMutation);
        Assert.Equal(new byte[] { 2 }, fault.BytesAfterMutation);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Null(replayFailure);
        Assert.Equal(11L, observed);
        Assert.Equal(new byte[] { 1 }, Assert.IsType<byte[]>(originalParameterValue));

        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
