namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains an actual Graph frame through later native locking reads after its marker is ready.</summary>
public sealed class GraphNativeProtectionReadLifetimeTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeProtectionReadLifetimeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets held-range, maximum and payload reads with every serialized same-frame transition.</summary>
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
                foreach (var path in new[] { "range", "page", "payload" })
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

    /// <summary>Gets every serialized transition during original native reader cleanup.</summary>
    public static TheoryData<string, string> CleanupCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var action in new[] { "effect", "complete", "compensate", "dispose" })
                {
                    result.Add(targets[index].Alias, action);
                }
            }

            return result;
        }
    }

    /// <summary>A ready earlier marker cannot release a later actual protection read or admit its effects.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AcquireAsync_PendingNativeProtectionRead_KeepsAnExistingMarkerAndScopeOwned(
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

        var suspended = new ProtectionSuspension(phase: "executing", cleanupCancellationToken: cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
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

        if (path is "payload")
        {
            // WHY: An empty maximum finishes the cursor before its separate payload owner can be observed.
            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
                cancellationToken);
        }

        var prefix = new Dictionary<IProperty, object?> { [key] = 702L };
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken);
        range.RequireCurrent(frame);
        using var cursor = path is "page" or "payload"
            ? range.OpenCursor([key])
            : null;

        var readyBeforeObservation = boundary.HasQualifiedRollbackMarker;
        var closedBeforeObservation = database.Probe.OpenReaders == 0;
        var primary = new IOException("The callback attempted to compensate a pending native protection read.");
        var accepted = false;
        suspended.TableAddress = range.Table.Address;
        suspended.Path = path;
        suspended.Armed = true;

        // Act
        var pending = Record
            .ExceptionAsync(async () =>
            {
                if (path == "range")
                {
                    using var later = await MySqlGraphPhysicalSource.AcquireAsync(

                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        frame,
                        metadata,
                        prefix,
                        cancellationToken);

                    // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                    // teardown.
                    // ReSharper disable once AccessToDisposedClosure
                    later.RequireCurrent(frame);
                    accepted = true;
                }
                else
                {
                    // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                    // teardown.
                    // ReSharper disable once AccessToDisposedClosure
                    using var page = await (cursor
                            ?? throw new InvalidOperationException("The actual native page cursor is absent."))
                        .ReadAsync(4, cancellationToken);

                    accepted = path is "payload"
                        ? page is { Count: 1 } && Equals(page.Value(0, key), 702L)
                        : page is null || page.Count == 0;
                }
            })
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException(
                "The actual native protection read missed its callback.",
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
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompleteAsync(cancellationToken);
                        break;
                    case "compensate":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompensateAsync(primary, cancellationToken);
                        break;
                    case "dispose":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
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

        // WHY: The Act phase deliberately closes cursor and range before Exception? finalizationFailure = null; and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        cursor?.Dispose();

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

    /// <summary>Keeps cleanup and its closed-reader handoff under the same actual pending producer.</summary>
    [Theory]
    [MemberData(nameof(CleanupCases))]
    public async Task DisposeAsync_CleanupAndClosedNativeReader_KeepTheSameOwnerUntilCompletion(
        string target,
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

        var suspended = new ProtectionSuspension("cleanup", cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is absent.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        var prefix = new Dictionary<IProperty, object?> { [key] = 702L };
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken);
        var readyBeforeObservation = boundary.HasQualifiedRollbackMarker;
        var closedBeforeObservation = database.Probe.OpenReaders == 0;
        var primary = new IOException("The callback attempted compensation during actual reader cleanup.");
        suspended.TableAddress = range.Table.Address;
        suspended.Armed = true;
        var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            frame,
            range.Table,
            null,
            prefix,
            "PRIMARY",
            MySqlGraphWriterLock.Update,
            cancellationToken);

        var native = read.RequireNativeReader();

        while (await native.ReadAsync(cancellationToken))
        {
            execution.AcquireTransition();
        }

        // Act
        var pending = Record
            .ExceptionAsync(async () => await read.DisposeAsync())
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException("Original native cleanup missed its actual callback.", await pending);
        }

        var reentrant = Record
            .ExceptionAsync(async () => await read.DisposeAsync())
            .AsTask();

        var reentrantCompletedBeforeRelease = reentrant.IsCompleted;
        var cleanupCompletedBeforeRelease = pending.IsCompleted;
        var attempt = Record
            .ExceptionAsync(async () =>
            {
                switch (action)
                {
                    case "effect":
                        boundary.RecordPossibleEffect();
                        break;
                    case "complete":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompleteAsync(cancellationToken);
                        break;
                    case "compensate":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompensateAsync(primary, cancellationToken);
                        break;
                    case "dispose":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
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
        var cleanupFailure = await pending;
        var reentrantFailure = await reentrant;
        var attemptFailure = await attempt;
        var closedBeforeCompletion = native.IsClosed && database.Probe.OpenReaders == 0;
        var closedEffectFailure = Record.Exception(boundary.RecordPossibleEffect);
        var effectsBeforeCompletion = boundary.EffectsMayHaveDispatched;
        var completionFailure = await Record.ExceptionAsync(async () => await read.CompleteAsync(cancellationToken));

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
                if (completionFailure is null
                    && boundary.PrimaryFailure is null)
                {
                    await frame.CompleteAsync(cancellationToken);
                }
                else
                {
                    await frame.CompensateAsync(
                        boundary.PrimaryFailure ?? completionFailure ?? primary,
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
        Assert.Same(native, suspended.NativeReader);
        Assert.False(cleanupCompletedBeforeRelease);
        Assert.True(reentrantCompletedBeforeRelease);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(reentrantFailure)
                .Reason);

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

        Assert.Null(cleanupFailure);
        Assert.True(closedBeforeCompletion);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(closedEffectFailure)
                .Reason);

        Assert.False(effectsBeforeCompletion);
        Assert.Null(completionFailure);
        Assert.Null(finalizationFailure);
        Assert.Null(disposalFailure);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private sealed class ProtectionSuspension : DbCommandInterceptor
    {
        private readonly CancellationToken _cleanupToken;
        private readonly string _phase;

        private DbCommand? _observedCommand;

        public ProtectionSuspension(
            string phase,
            CancellationToken cleanupCancellationToken
        )
        {
            _phase = phase;
            _cleanupToken = cleanupCancellationToken;
        }

        internal string? TableAddress { get; set; }
        internal string Path { get; set; } = "range";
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
            if (Armed
                && TableAddress is { } address
                && command.CommandText.StartsWith("SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains($$""" FROM {{address}}""", StringComparison.Ordinal)
                && command.CommandText.Contains(" FOR UPDATE", StringComparison.Ordinal)
                && MatchesRead(command.CommandText))
            {
                _observedCommand = command;
                NativeCommand = command is MySqlCommand;

                if (_phase == "executing")
                {
                    Armed = false;
                    Calls++;
                    Entered.TrySetResult(true);
                    await Release.Task.WaitAsync(cancellationToken);
                }
            }

            return result;
        }

        private bool MatchesRead(
            string sql
        ) => Path switch
        {
            "page" => sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal),
            "payload" => sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal),
            _ => sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
        };

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (ReferenceEquals(command, _observedCommand))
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
                && Armed
                && ReferenceEquals(command, _observedCommand))
            {
                Armed = false;
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(_cleanupToken);
            }

            return result;
        }
    }
}
