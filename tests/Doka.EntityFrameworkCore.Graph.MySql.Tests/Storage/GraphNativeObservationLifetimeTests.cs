namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains the actual Graph frame while genuine tableless native observations are pending.</summary>
public sealed class GraphNativeObservationLifetimeTests
{
    private const string CatalogSql = """
        SELECT TABLE_NAME
        FROM information_schema.TABLES
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @metadataTable
        """;

    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeObservationLifetimeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both actual native scalar paths and every serialized scope transition.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var path in new[] { "equality", "ordering" })
                {
                    foreach (var action in new[] { "effect", "complete", "compensate", "dispose" })
                    {
                        result.Add(targets[index].Alias, path, action);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Gets both typed observation owner kinds on qualified native profiles.</summary>
    public static TheoryData<string, string> OwnerCases => NativeCases(["scalar", "metadata"]);

    /// <summary>Gets actual catalog dispatch and original-reader cleanup suspension.</summary>
    public static TheoryData<string, string> CatalogCases => NativeCases(["executing", "cleanup"]);

    /// <summary>Gets foreign-frame and same-model foreign-table rejection.</summary>
    public static TheoryData<string, string> ForeignCases => NativeCases(["frame", "metadata"]);

    /// <summary>Rejects same-frame advancement before it can mutate the ready boundary or release its gates.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task MatchMappedAsync_PendingNativeScalar_KeepsAnExistingMarkerAndScopeOwned(
        string target,
        string path,
        string action
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var suspended = new ScalarSuspension();
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is absent.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);

        range.RequireCurrent(frame);
        var readyBeforeObservation = boundary.HasQualifiedRollbackMarker;
        var closedBeforeObservation = database.Probe.OpenReaders == 0;
        var mapping = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var graphKey = binding.Descriptor.Sources.First(source => source.GraphKey is not null)
                .GraphKey
            ?? throw new InvalidOperationException("The actual graph operand has no canonical key.");

        var primary = new IOException("The callback attempted to compensate a pending native observation.");
        var accepted = false;
        suspended.Armed = true;

        // Act
        var pending = Record
            .ExceptionAsync(async () =>
            {
                accepted = path == "equality"
                    ? await MySqlGraphNativeLiteralEquality.MatchMappedAsync(

                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        frame,
                        mapping,
                        null,
                        "same",
                        "same",
                        cancellationToken)
                    : await MySqlGraphNativeLiteralEquality.CompareKeysAsync(

                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        frame,
                        graphKey,
                        [702L],
                        [702L],
                        cancellationToken)
                    == 0;
            })
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException(
                "The actual native scalar did not reach its suspended callback.",
                await pending);
        }

        var attempt = Record
            .ExceptionAsync(async () =>
            {
                switch (action)
                {
                    case "effect":
                        boundary.RecordPossibleEffect();
                        break;
                    case "complete":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompleteAsync(cancellationToken);
                        break;
                    case "compensate":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompensateAsync(primary, cancellationToken);
                        break;
                    case "dispose":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // WHY: Frame is explicitly released at the selected test transition and again on the final
                        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path
                        // using owner.
                        // ReSharper disable once AccessToDisposedClosure
                        // ReSharper disable once DisposeOnUsingVariable
                        await frame.DisposeAsync();
                        break;
                    default:
                        throw new InvalidOperationException("The actual lifecycle action is absent.");
                }
            })
            .AsTask();

        var completedBeforeRelease = attempt.IsCompleted;
        var releasedWhilePending = boundary.GatesReleased;
        var markerReleasedWhilePending = boundary.MarkerReleased;
        var effectsWhilePending = boundary.EffectsMayHaveDispatched;
        var primaryWhilePending = boundary.PrimaryFailure;
        suspended.Release.TrySetResult(true);
        var observationFailure = await pending;
        var attemptFailure = await attempt;

        // WHY: The Act phase deliberately closes range before Exception? finalizationFailure = null; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        Exception? finalizationFailure = null;

        if (!boundary.GatesReleased)
        {
            finalizationFailure = await Record.ExceptionAsync(async () =>
            {
                if (observationFailure is null
                    && boundary.PrimaryFailure is null)
                {
                    await frame.CompleteAsync(cancellationToken);
                }
                else
                {
                    await frame.CompensateAsync(
                        boundary.PrimaryFailure ?? observationFailure ?? primary,
                        CancellationToken.None);
                }
            });
        }

        // WHY: This explicit frame.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var disposalFailure = await Record.ExceptionAsync(async () => await frame.DisposeAsync());
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(readyBeforeObservation);
        Assert.True(closedBeforeObservation);
        Assert.True(suspended.NativeCommand);
        Assert.Equal(1, suspended.Calls);
        Assert.True(completedBeforeRelease);
        Assert.False(releasedWhilePending);
        Assert.False(markerReleasedWhilePending);
        Assert.False(effectsWhilePending);
        Assert.Null(primaryWhilePending);

        if (action == "effect")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(attemptFailure)
                    .Reason);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(attemptFailure);
        }

        Assert.Null(observationFailure);
        Assert.True(accepted);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.Null(finalizationFailure);
        Assert.Null(disposalFailure);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Finishes an already-started reader cleanup after its forward demand is canceled.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveCatalogAsync_CanceledDemand_CannotAbandonPendingNativeReaderCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var suspended = new CatalogSuspension("cleanup", cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);

        // WHY: Only the individual read demand is canceled; the outer scope still owns completion and release.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // WHY: Capture the token value without capturing its disposable source; later cancellation still reaches it.
        var demandCancellationToken = demand.Token;

        // Act
        var pending = Record

            // WHY: The competing lifecycle actor and pending observation are both awaited before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            .ExceptionAsync(() => ObserveCatalogAsync(

                // WHY: The pending catalog task is joined before this frame is disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: The catalog task is released and joined before this range is disposed.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                demandCancellationToken))
            .AsTask();

        bool completedWhileCleanupPending;
        bool gatesReleasedWhileCleanupPending;

        try
        {
            var entered = await Task
                .WhenAny(pending, suspended.Entered.Task)
                .WaitAsync(cancellationToken);

            if (ReferenceEquals(entered, pending))
            {
                throw new InvalidOperationException(
                    "The native reader did not enter its cleanup callback.",
                    await pending);
            }

            // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
            // ReSharper disable once MethodHasAsyncOverload
            demand.Cancel();
            completedWhileCleanupPending = pending.IsCompleted;
            gatesReleasedWhileCleanupPending = boundary.GatesReleased;
        }
        finally
        {
            suspended.Release.TrySetResult(true);
        }

        var failure = await pending;

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var retainedHost = ReferenceEquals(host,
        // context.Database.CurrentTransaction); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retainedHost = ReferenceEquals(host, context.Database.CurrentTransaction);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(demand.IsCancellationRequested);
        Assert.Equal(demand.Token, suspended.ForwardToken);
        Assert.False(completedWhileCleanupPending);
        Assert.False(gatesReleasedWhileCleanupPending);
        Assert.Null(failure);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.True(retainedHost);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A copied former loan cannot end a newer observation on the same actual owner.</summary>
    [Theory]
    [MemberData(nameof(OwnerCases))]
    public async Task BeginObservation_DisposingACopiedOldObservation_KeepsTheNewOwnerPending(
        string target,
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // Act
        using var first = BeginObservation(frame, range, metadata, kind, cancellationToken);
        var copied = first;

        // WHY: The explicit release of first creates the expired/released-owner state tested by the following
        // operation (using var current = BeginObservation(frame, range, metadata, kind, cancellationToken););
        // automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        using var current = BeginObservation(frame, range, metadata, kind, cancellationToken);
        copied.Dispose();
        frame.Validate(cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release current before the following parent proof/frame finalization (var readyEffect =
        // Record.Exception(frame.RequireEffectBoundary);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.Null(readyEffect);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Failed nested observation entry preserves the original slot and its return token.</summary>
    [Theory]
    [MemberData(nameof(OwnerCases))]
    public async Task BeginObservation_ARejectedNestedObservation_DoesNotReplaceOrStrandItsOriginalOwner(
        string target,
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // Act
        using var original = BeginObservation(frame, range, metadata, kind, cancellationToken);
        var rejected = Record.Exception(() =>
        {
            using var nested = BeginObservation(

                // WHY: Record.Exception finishes this nested-observation check while the original frame and range are
                // still owned.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: Record.Exception finishes this nested-observation check while the original frame and range are
                // still owned.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                kind == "scalar"
                    ? "metadata"
                    : "scalar",
                cancellationToken);
        });

        frame.Validate(cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release original before the following parent proof/frame finalization (var readyEffect =
        // Record.Exception(frame.RequireEffectBoundary);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        original.Dispose();
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.Null(readyEffect);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A native metadata loan requires the exact live frame and mapped table of its held range.</summary>
    [Theory]
    [MemberData(nameof(ForeignCases))]
    public async Task BeginNativeMetadataObservation_ForeignFrameOrMetadata_CannotBorrowAGenuineHeldRange(
        string target,
        string foreign
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);
        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherContext
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        var otherMetadata = context.Model.FindEntityType(typeof(NativeNode))
            ?? throw new InvalidOperationException("The actual foreign mapped table is absent.");

        // Act
        var rejected = Record.Exception(() =>
        {
            using var invalid = foreign == "frame"

                // WHY: Record.Exception completes this ownership check before either frame or the held range is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                ? otherFrame.BeginNativeMetadataObservation(

                    // ReSharper disable once AccessToDisposedClosure
                    range,
                    metadata,
                    cancellationToken)

                // WHY: Record.Exception completes this ownership check before either frame or the held range is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                : frame.BeginNativeMetadataObservation(

                    // ReSharper disable once AccessToDisposedClosure
                    range,
                    otherMetadata,
                    cancellationToken);
        });

        var readyEffect = Record.Exception(frame.RequireEffectBoundary);
        using var valid = frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release valid and range before the following parent proof/frame finalization (await
        // otherFrame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        valid.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await otherFrame.CompleteAsync(cancellationToken);

        // WHY: Release otherFrame before the following parent proof/frame finalization (await
        // otherHost.RollbackAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await otherFrame.DisposeAsync();
        await otherHost.RollbackAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Null(readyEffect);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.True(otherBoundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Holds the same native range loan through real catalog callbacks and EF reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(CatalogCases))]
    public async Task ObserveCatalogAsync_HeldRangeCatalogObservation_BlocksSameFrameEffectsThroughReaderCleanup(
        string target,
        string phase
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var suspended = new CatalogSuspension(phase, cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // Act
        var pending = Record

            // WHY: The competing lifecycle actor and pending observation are both awaited before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            .ExceptionAsync(() => ObserveCatalogAsync(

                // WHY: The pending catalog task is joined before this frame is disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: The pending catalog task is joined before this range is explicitly disposed.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                cancellationToken))
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException(
                "The actual native catalog did not reach its suspended callback.",
                await pending);
        }

        var effect = Record.Exception(boundary.RecordPossibleEffect);
        var disposal = Record

            // WHY: The competing lifecycle actor and pending observation are both awaited before final resource
            // teardown.
            // WHY: The Act phase deliberately closes frame before .AsTask(); and the subsequent native-state/cleanup
            // assertions; the using declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once AccessToDisposedClosure
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await frame.DisposeAsync())
            .AsTask();

        var rejectedBeforeRelease = disposal.IsCompleted;
        var gatesWhilePending = boundary.GatesReleased;
        var effectsWhilePending = boundary.EffectsMayHaveDispatched;
        var markerReleasedWhilePending = boundary.MarkerReleased;
        suspended.Release.TrySetResult(true);
        var observationFailure = await pending;
        var disposalFailure = await disposal;
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(rejectedBeforeRelease);
        Assert.Equal(1, suspended.Calls);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(effect)
                .Reason);

        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.False(gatesWhilePending);
        Assert.False(effectsWhilePending);
        Assert.False(markerReleasedWhilePending);
        Assert.Null(observationFailure);
        Assert.Null(readyEffect);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static TheoryData<string, string> NativeCases(
        string[] variants
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            foreach (var variant in variants)
            {
                result.Add(targets[index].Alias, variant);
            }
        }

        return result;
    }

    private static IEntityType RequiredMetadata(
        NativeContext context
    ) => context.Model.FindEntityType(typeof(NativeGraphInstance))
        ?? throw new InvalidOperationException("The actual native instance table is absent.");

    private static ValueTask<MySqlGraphPhysicalSource.Range> AcquireRangeAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        return MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);
    }

    private static MySqlGraphMutationScope.NativeObservation BeginObservation(
        MySqlGraphMutationScope frame,
        MySqlGraphPhysicalSource.Range range,
        IEntityType metadata,
        string kind,
        CancellationToken cancellationToken
    ) => kind == "scalar"
        ? frame.BeginNativeScalarObservation(cancellationToken)
        : frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);

    private static async Task ObserveCatalogAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphPhysicalSource.Range range,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);
        var owner = new MySqlGraphNativeMetadataReader(frame);
        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native catalog text mapping is absent.");

        var table = metadata.GetTableName()
            ?? throw new InvalidOperationException("The actual native catalog table is absent.");

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var found = false;

        try
        {
            var dispatched = await owner.ReadAsync(
                CatalogSql,
                [new MySqlGraphParameter("metadataTable", mapping, table, false)],
                cancellationToken);

            reader = dispatched.Reader;
            var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            found = await native.ReadAsync(cancellationToken)
                && native.GetString(0) == table
                && !await native.ReadAsync(cancellationToken);

            owner.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await owner.DisposeAsync(reader, failure);
        GraphReadCleanup.Throw(failure);
        range.RequireCurrent(frame);

        if (!found)
        {
            throw new InvalidOperationException("The actual native table catalog returned no exact row.");
        }
    }

    private sealed class CatalogSuspension : DbCommandInterceptor
    {
        private readonly CancellationToken _cleanupToken;
        private readonly string _phase;

        public CatalogSuspension(
            string phase,
            CancellationToken cleanupCancellationToken
        )
        {
            _phase = phase;
            _cleanupToken = cleanupCancellationToken;
        }

        internal CancellationToken ForwardToken { get; private set; }
        internal int Calls { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                ForwardToken = cancellationToken;
            }

            if (_phase == "executing"
                && command.CommandText == CatalogSql)
            {
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                NativeReader = result;
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (_phase == "cleanup"
                && command.CommandText == CatalogSql)
            {
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(_cleanupToken);
            }

            return result;
        }
    }

    private sealed class ScalarSuspension : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool NativeCommand { get; private set; }
        internal int Calls { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && IsActualScalar(command.CommandText))
            {
                Armed = false;
                NativeCommand = command is MySqlCommand;
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsActualScalar(command.CommandText))
            {
                NativeReader = result;
            }

            return ValueTask.FromResult(result);
        }

        private static bool IsActualScalar(
            string sql
        ) => sql.StartsWith("SELECT ", StringComparison.Ordinal)
            && sql.Contains("@literal0", StringComparison.Ordinal)
            && !sql.Contains(" FROM ", StringComparison.Ordinal);
    }
}
