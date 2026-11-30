namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises authoritative typed reads with actual native data and independent Host cleanup owners.</summary>
public sealed class GraphTypedPointReaderOwnershipTests
{
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly int[] s_expectedInt1 = [1];

    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<ReaderFault?> s_bodyFault = new();
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphTypedPointReaderOwnershipTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Pairs each real selected server with one bounded ownership schedule.</summary>
    public static TheoryData<string, string> OwnershipSchedules
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var schedule in new[]
                    {
                        "original",
                        "wrapper",
                        "forged-value",
                        "forged-ordinal",
                        "redirect",
                        "cancel",
                        "suppress",
                        "close",
                        "dispose",
                        "body-close-dispose",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

    /// <summary>Runs the independent mutable binary point-template counter once per selected server.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Revokes one real native input page before or after the exact scratch dispatch.</summary>
    public static TheoryData<string, string> WorkspaceInputSchedules
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var schedule in new[]
                    {
                        "current",
                        "initialized-release",
                        "executing-release",
                        "executed-release",
                        "executed-throw-release",
                        "completed-release",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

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
        var identity =
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(TypedReaderEdge.Id))!);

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

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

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

        if (schedule is "original" or "wrapper" or "forged-value" or "forged-ordinal")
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
                "The genuine binary page premise failed. Original native header: "
                + fault.NativeHeader,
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
            .ProviderOperand(
                0,
                source.Metadata.FindProperty(nameof(TypedReaderEdge.Storage))!)
            .Parameter(
                source.Metadata.FindProperty(nameof(TypedReaderEdge.Storage))!,
                "original");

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

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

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
        await using var command = new MySqlCommand();
        Assert.Equal(
            new byte[] { 1 },
            Assert.IsType<byte[]>(
                MySqlGraphCommand.BindNativeParameter(
                        command,
                        original)
                    .Value));

        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Records ordinary EF cleanup when its Host cancels in the actual executed-reader callback.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToListAsync_OrdinaryEfCancellation_ControlRecordsActualReturnedReaderCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var fault = new OrdinaryCancellationFault(operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // WHY: A captured locator keeps the parameterized query shape used by this reader-ownership control.
        // ReSharper disable once ConvertToConstant.Local
        var locator = 1L;

        List<long>? observed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            observed = await context
                .Set<TypedReaderLongEdge>()
                .Where(value => value.Storage == locator)
                .Select(value => value.Id)
                .ToListAsync(operation.Token);
        });

        var nativeClosed = fault.NativeReader?.IsClosed;
        var hostDisposals = fault.Reader?.DisposeCount;
        var registrations = database.Probe.OpenReaders;

        if (fault is { NativeReader.IsClosed: false, Reader: { } abandoned })
        {
            // WHY: Preserve the failed control's real leak observation before isolated fixture cleanup.
            await abandoned.DisposeAsync();
        }

        var live = await ScalarAsync(context, cancellationToken);
        _output.WriteLine(
            "Ordinary EF control: native closed="
            + nativeClosed
            + "; Host disposals="
            + hostDisposals
            + "; EF close callback="
            + (fault.ClosingReader is not null)
            + "; EF dispose callback="
            + (fault.DisposingReader is not null)
            + "; EF probe registrations="
            + registrations.ToString(CultureInfo.InvariantCulture));

        // Assert
        Assert.True(operation.IsCancellationRequested);
        Assert.Equal(1, fault.ExecutedCount);

        if (failure is null)
        {
            Assert.Equal(s_expectedLong11L, observed);
        }
        else
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);

            Assert.Null(observed);
        }

        Assert.True(nativeClosed);
        Assert.Equal(1, hostDisposals);
        Assert.Equal(1, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);

        if (fault.ClosingReader is { } closing)
        {
            Assert.Same(fault.Reader, closing);
        }

        if (fault.DisposingReader is { } disposing)
        {
            Assert.Same(fault.Reader, disposing);
        }
    }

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

        // ReSharper disable once DisposeOnUsingVariable
        otherCurrent.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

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
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteWorkspaceAsync(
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

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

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

        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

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

    /// <summary>Runs as an EF client projection after the genuine native value has been read.</summary>
    public static long ReadBody(
        long value
    )
    {
        var fault = s_bodyFault.Value ?? throw new InvalidOperationException("The body-failure fixture is absent.");
        fault.BodyValue = value;

        throw fault.Primary;
    }

    private static void AssertFailure(
        string schedule,
        Exception? failure,
        ReaderFault fault,
        MySqlGraphMutationBoundary boundary,
        CancellationToken operationCancellationToken
    )
    {
        switch (schedule)
        {
            case "redirect":
                Assert.Equal(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(failure)
                        .Reason);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "cancel":
                Assert.Equal(
                    operationCancellationToken,
                    Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                        .CancellationToken);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "suppress":
                Assert.Equal(
                    GraphQueryFailureReason.QualificationUndetermined,
                    Assert.IsType<GraphQueryException>(failure)
                        .Reason);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "close":
                Assert.Same(fault.CloseFailure, failure);
                Assert.Empty(boundary.CleanupFailures);

                break;
            case "dispose":
                Assert.Same(fault.DisposeFailure, failure);
                Assert.Empty(boundary.CleanupFailures);

                break;
            case "body-close-dispose":
                Assert.Equal(11L, fault.BodyValue);
                Assert.Same(fault.Primary, failure);
                Assert.Collection(
                    boundary.CleanupFailures,
                    value => Assert.Same(fault.CloseFailure, value),
                    value => Assert.Same(fault.DisposeFailure, value));

                break;
            default:
                throw new InvalidOperationException("Unknown typed ownership failure schedule.");
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool longLocator = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            longLocator
                ? ConfigureLong
                : Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `TypedReaderGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """INSERT INTO `TypedReaderNodes` (`Id`, `GraphId`) VALUES (1, 7), (2, 7), (3, 7)""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `TypedReaderEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`) VALUES{{
                    (longLocator
                        ? " (1, 7, 11, 1, 2, 0), (2, 7, 12, 2, 3, 0)"
                        : " (X'01', 7, 11, 1, 2, 0), (X'02', 7, 12, 2, 3, 0)")
                }}
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void ConfigureLong(
        ModelBuilder model
    )
    {
        model
            .Entity<TypedReaderInstance>()
            .ToTable("TypedReaderGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderInstance>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderNode>()
            .ToTable("TypedReaderNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderNode>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderLongEdge>()
            .ToTable("TypedReaderEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<TypedReaderLongEdge>()
            .Property(value => value.Storage)
            .ValueGeneratedNever();

        model.HasGraph<TypedReaderLongGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<TypedReaderInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<TypedReaderNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<TypedReaderLongEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To);

                source.Costs(GraphCosts.Int64("native"), cost => cost.Read(value => value.Cost));
            });
        });
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<TypedReaderInstance>()
            .ToTable("TypedReaderGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderInstance>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderNode>()
            .ToTable("TypedReaderNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderNode>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderEdge>()
            .ToTable("TypedReaderEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<TypedReaderEdge>()
            .Property(value => value.Storage)
            .HasColumnType("varbinary(16)")
            .HasMaxLength(16)
            .ValueGeneratedNever();

        model.HasGraph<TypedReaderGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<TypedReaderInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<TypedReaderNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<TypedReaderEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To);

                source.Costs(GraphCosts.Int64("native"), cost => cost.Read(value => value.Cost));
            });
        });
    }

    private static async Task<(long Rows, long Sum)> ReadWorkspaceInputsAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""SELECT COUNT(*), COALESCE(SUM(`Value`), 0) FROM `{{name}}`""";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var result = (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
            Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture));

        Assert.False(await reader.ReadAsync(cancellationToken));
        Assert.False(await reader.NextResultAsync(cancellationToken));

        return result;
    }

    private static async Task<int> ScalarAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = "SELECT 1";

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private sealed class WorkspaceInputFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly string _schedule;

        public WorkspaceInputFault(
            string name,
            string schedule
        )
        {
            _name = name;
            _schedule = schedule;
        }

        internal bool Armed { get; set; }
        internal Action? Release { get; set; }
        internal int ExecutingCount { get; private set; }
        internal int ExecutedCount { get; private set; }
        internal Exception Primary { get; } = new IOException("Host failed after genuine scratch completion.");

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _schedule is "initialized-release")
            {
                Release!();
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                ExecutingCount++;

                if (_schedule is "executing-release")
                {
                    Release!();
                }
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                ExecutedCount++;

                if (_schedule is "executed-release" or "executed-throw-release")
                {
                    Release!();
                }

                if (_schedule is "executed-throw-release")
                {
                    throw Primary;
                }
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith($$"""INSERT INTO `{{_name}}`""", StringComparison.Ordinal);
    }

    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _operation;
        private readonly string _schedule;

        public ReaderFault(
            string schedule,
            CancellationTokenSource operation
        )
        {
            _schedule = schedule;
            _operation = operation;
        }

        internal bool Armed { get; set; }
        internal int ExecutingCount { get; private set; }
        internal int ExecutedCount { get; private set; }
        internal int MutationCount { get; private set; }
        internal bool SameMutableValue { get; private set; }
        internal byte[]? BytesBeforeMutation { get; private set; }
        internal byte[]? BytesAfterMutation { get; private set; }
        internal long? BodyValue { get; set; }
        internal MySqlDataReader? NativeReader { get; private set; }
        internal DbDataReader? Reader { get; private set; }
        internal string? NativeHeader { get; private set; }
        internal DbDataReader? ClosingReader { get; private set; }
        internal DbDataReader? DisposingReader { get; private set; }
        internal Exception Primary { get; } = new InvalidOperationException("Typed client projection failed.");
        internal Exception CloseFailure { get; } = new IOException("Independent Host reader close failed.");
        internal Exception DisposeFailure { get; } = new IOException("Independent Host reader disposal failed.");

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            ExecutingCount++;

            if (_schedule is "redirect" or "binary-in-place")
            {
                // WHY: Inspect the existing native parameters without changing collection membership.
                for (var parameterIndex = 0; parameterIndex < command.Parameters.Count; parameterIndex++)
                {
                    var parameter = command.Parameters[parameterIndex];
                    if (!parameter
                        .ParameterName
                        .TrimStart('@')
                        .StartsWith(
                            "doka_point_0_",
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (_schedule is "binary-in-place")
                    {
                        var bytes = Assert.IsType<byte[]>(parameter.Value);

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        BytesBeforeMutation = bytes.ToArray();
                        bytes[0] = 2;
                        SameMutableValue = ReferenceEquals(bytes, parameter.Value);

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        BytesAfterMutation = bytes.ToArray();
                        MutationCount++;
                    }
                    else
                    {
                        parameter.Value = 2L;
                    }
                }
            }
            else if (_schedule is "suppress")
            {
                var table = new DataTable();
                table.Columns.Add("Id", typeof(long));
                table.Columns.Add("Sequence", typeof(int));
                table.Rows.Add(999L, 0);
                Reader = new OwnedReader(table.CreateDataReader(), this, _schedule);

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(Reader));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                && result is MySqlDataReader native
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                var fields = new string[native.FieldCount];

                for (var ordinal = 0; ordinal < fields.Length; ordinal++)
                {
                    fields[ordinal] = native.GetName(ordinal)
                        + ":"
                        + native.GetFieldType(ordinal)
                            .FullName
                        + ":"
                        + native.GetDataTypeName(ordinal);
                }

                NativeHeader = "FieldCount="
                    + native.FieldCount.ToString(CultureInfo.InvariantCulture)
                    + ";"
                    + string.Join(";", fields);
            }

            if (!Matches(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            ExecutedCount++;
            NativeReader = result as MySqlDataReader;
            Reader = _schedule is "original" or "suppress"
                ? result
                : new OwnedReader(result, this, _schedule);

            if (_schedule is "cancel")
            {
                _operation.Cancel();
            }

            return ValueTask.FromResult(Reader);
        }

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && ReferenceEquals(eventData.DataReader, Reader))
            {
                ClosingReader = eventData.DataReader;
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && ReferenceEquals(eventData.DataReader, Reader))
            {
                DisposingReader = eventData.DataReader;
            }

            return result;
        }

        private bool Matches(
            DbCommand command,
            CommandSource source
        ) => Armed
            && source is CommandSource.LinqQuery
            && command.CommandText.Contains("`Id`", StringComparison.Ordinal)
            && command
                .Parameters
                .Cast<DbParameter>()
                .Any(parameter => parameter
                    .ParameterName
                    .TrimStart('@')
                    .StartsWith("doka_point_0_", StringComparison.Ordinal));
    }

    private sealed class OrdinaryCancellationFault : DbCommandInterceptor
    {
        private readonly ReaderFault _cleanup;
        private readonly CancellationTokenSource _operation;

        public OrdinaryCancellationFault(
            CancellationTokenSource operation
        )
        {
            _operation = operation;
            _cleanup = new ReaderFault("ordinary-control", operation);
        }

        internal int ExecutedCount { get; private set; }
        internal MySqlDataReader? NativeReader { get; private set; }
        internal OwnedReader? Reader { get; private set; }
        internal DbDataReader? ClosingReader { get; private set; }
        internal DbDataReader? DisposingReader { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                ExecutedCount++;
                NativeReader = Assert.IsType<MySqlDataReader>(result);
                Reader = new OwnedReader(result, _cleanup, "ordinary-control");
                _operation.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (ReferenceEquals(eventData.DataReader, Reader))
            {
                ClosingReader = eventData.DataReader;
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (ReferenceEquals(eventData.DataReader, Reader))
            {
                DisposingReader = eventData.DataReader;
            }

            return result;
        }
    }

    private sealed class SourceDependencyFault : DbCommandInterceptor
    {
        internal Action? OnRead { get; set; }
        internal int ExecutedCount { get; private set; }
        internal MySqlDataReader? Reader { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (OnRead is { } callback
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                OnRead = null;
                ExecutedCount++;
                Reader = Assert.IsType<MySqlDataReader>(result);
                callback();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class OwnedReader : ForwardingDbDataReader
    {
        private readonly ReaderFault _fault;
        private readonly string _schedule;

        public OwnedReader(
            DbDataReader inner,
            ReaderFault fault,
            string schedule
        )
            : base(inner)
        {
            _fault = fault;
            _schedule = schedule;
        }

        internal int CloseCount { get; private set; }
        internal int DisposeCount { get; private set; }
        internal int DataGetterCalls { get; private set; }

        public override long GetInt64(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-value"
                ? 999L
                : Inner.GetInt64(ordinal);
        }

        public override int GetInt32(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-ordinal"
                ? 99
                : Inner.GetInt32(ordinal);
        }

        public override object GetValue(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-value"
                ? 999L
                : Inner.GetValue(ordinal);
        }

        public override T GetFieldValue<T>(
            int ordinal
        )
        {
            DataGetterCalls++;

            return Inner.GetFieldValue<T>(ordinal);
        }

        protected override void CloseReader()
        {
            CloseCount++;
            Inner.Close();
            ThrowClose();
        }

        protected override async Task CloseReaderAsync()
        {
            CloseCount++;
            await Inner.CloseAsync();
            ThrowClose();
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                DisposeCount++;
                Inner.Dispose();
                ThrowDispose();
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeCount++;
            await Inner.DisposeAsync();
            ThrowDispose();
        }

        private void ThrowClose()
        {
            if (_schedule is "close" or "body-close-dispose")
            {
                throw _fault.CloseFailure;
            }
        }

        private void ThrowDispose()
        {
            if (_schedule is "dispose" or "body-close-dispose")
            {
                throw _fault.DisposeFailure;
            }
        }
    }

    /// <summary>Uses original graph identity independently of its native binary physical locator.</summary>
    public sealed class TypedReaderGraph : GraphAccess<long, long, long>;

    /// <summary>Uses the independently proven ordinary long primary-key carrier.</summary>
    public sealed class TypedReaderLongGraph : GraphAccess<long, long, long>;

    /// <summary>Separates the typed-reader lifecycle controls from binary wire qualification.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderLongEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderLongEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical long locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target node identity.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the narrow declared cost.</summary>
        public long Cost { get; set; }
    }

    /// <summary>Maps one actual graph population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderInstance : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph population key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Maps actual endpoint identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderNode : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Retains a native binary locator separate from its graph edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public byte[] Storage { get; set; } = [];

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target node identity.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the narrow declared cost.</summary>
        public long Cost { get; set; }
    }
}
