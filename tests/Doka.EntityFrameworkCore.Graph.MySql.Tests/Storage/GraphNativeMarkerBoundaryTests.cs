namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Proves native protection, marker order and final Host callback outcomes on real databases.</summary>
public sealed class GraphNativeMarkerBoundaryTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeMarkerBoundaryTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses every selected server with untouched and genuinely pre-enlisted Host transactions.</summary>
    public static TheoryData<string, bool> Participants
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises final callback suppression, actual reader wrapping and native cleanup failures.</summary>
    public static TheoryData<string, string> Failures
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var mode in new[]
                    {
                        "suppress-read",
                        "throw-read",
                        "dispose-read",
                        "suppress-create",
                        "throw-creating",
                        "throw-created",
                        "rewrite-read",
                        "rewrite-initialized",
                    })
                {
                    cases.Add(targets[index].Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses the actual Creating and Created callback suspension phases on every selected server.</summary>
    public static TheoryData<string, bool> Suspensions => Participants;

    /// <summary>Rejects a forgotten first protection producer before any original command dispatch.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_OpeningAlone_DoesNotCreateAMarkerOrAdmitOriginalEffects(
        string target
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        await scope.CompensateAsync(
            error ?? throw new InvalidOperationException("The first effect was admitted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var rows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var rows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(0L, rows);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains real empty-range locks after compensation without fixture-only engine priming.</summary>
    [Theory]
    [MemberData(nameof(Participants))]
    public async Task ProtectAsync_CompletedNativeProtection_PrecedesTheMarkerAndRetainsActualLocks(
        string target,
        bool preEnlisted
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
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (preEnlisted)
        {
            _ = await ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", cancellationToken);
        }

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var openedWithMarker = facts.MarkerCreated;
        await using var writerContext = database.CreateContext();
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string insert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
        var primary = new InvalidOperationException("The protected unit failed without original effects.");

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var established = facts.HasQualifiedRollbackMarker;
        var before = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));
        await scope.CompensateAsync(primary, cancellationToken);
        var after = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));

        // WHY: The Act phase deliberately closes scope before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        int? inserted = null;
        var final = await Record.ExceptionAsync(async () =>
        {
            inserted = await ExecuteAsync(writer, insert, cancellationToken);
        });

        // Assert
        Assert.False(openedWithMarker);
        Assert.True(established);
        Assert.True(facts.ProtectionEstablished);
        Assert.True(facts.MarkerCreationAttempted);
        Assert.True(facts.MarkerCreated);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(before)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(after)
                .Number);

        Assert.Null(final);
        Assert.Equal(1, inserted);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves final Host callbacks and rejects suppressed, failed or unfinished native evidence.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task ProtectAsync_FailedReadOrFinalHostMarkerCallbacks_CannotAdmitEffects(
        string target,
        string mode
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

        using var fake = new DataTable();
        fake.Columns.Add("Value", typeof(int));
        var primary = new IOException("The actual reader or Host marker callback failed.");
        var faults = new Faults(mode, primary, fake);
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ProtectAsync(scope, context, cancellationToken));
        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken));

        await scope.CompensateAsync(
            error ?? throw new InvalidOperationException("The failed proof was admitted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var beforeAbort = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var beforeAbort = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.NotNull(error);
        Assert.NotNull(effect);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0L, beforeAbort);
        Assert.Equal(
            mode is "suppress-create" or "throw-creating" or "throw-created",
            facts.MarkerCreationAttempted);

        if (mode is "throw-read" or "dispose-read" or "throw-creating" or "throw-created")
        {
            Assert.Same(primary, error);
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(error);
        }

        Assert.Equal(
            mode is "suppress-create" or "throw-creating" or "throw-created"
                ? 1
                : 0,
            faults.CreatingCalls);

        Assert.Equal(
            mode is "suppress-create" or "throw-created"
                ? 1
                : 0,
            faults.CreatedCalls);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Accepts a genuine decorated native reader by observing closure of its original driver reader.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_RealNativeReaderWrappingAndLaterTransactionInterceptors_PreserveTheBoundary(
        string target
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

        using var fake = new DataTable();
        var faults = new Faults("wrap-read", new IOException("Unused failure."), fake);
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var inserted = await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before var rows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var rows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, inserted);
        Assert.Equal(1L, rows);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(1, faults.CreatingCalls);
        Assert.Equal(1, faults.CreatedCalls);
        Assert.Equal(1, faults.WrappedReaders);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects cleanup and effects while an actual Host marker callback remains suspended.</summary>
    [Theory]
    [MemberData(nameof(Suspensions))]
    public async Task ProtectAsync_SuspendedMarkerCallbacks_KeepTheScopeSerializedUntilTheRealAwaitCompletes(
        string target,
        bool afterCreated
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

        var suspended = new Suspended(afterCreated);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var pending = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            .ExceptionAsync(() => ProtectAsync(

                // WHY: The pending protection task is awaited before this scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                scope,

                // WHY: The pending protection task is released and awaited before the context is disposed.
                // ReSharper disable once AccessToDisposedClosure
                context,
                cancellationToken))
            .AsTask();

        await suspended.Entered.Task.WaitAsync(cancellationToken);
        var beforeRelease = pending.IsCompleted;
        var disposal = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            // WHY: Scope is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await scope.DisposeAsync())
            .AsTask();

        var effect = Record
            .ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(

                // WHY: This probe races disposal against a pending read and joins every actor before final resource
                // teardown.
                // ReSharper disable once AccessToDisposedClosure
                scope.Lease,
                execution,
                "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
                null,
                cancellationToken))
            .AsTask();

        var disposalCompleted = disposal.IsCompleted;
        var effectCompleted = effect.IsCompleted;
        suspended.Release.TrySetResult(true);
        var markerFailure = await pending;
        var disposalFailure = await disposal;
        var effectFailure = await effect;
        await scope.CompleteAsync(cancellationToken);

        // WHY: Scope is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.False(beforeRelease);
        Assert.True(disposalCompleted);
        Assert.True(effectCompleted);
        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.IsType<InvalidOperationException>(effectFailure);
        Assert.Null(markerFailure);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a direct Scope call that skips post-read actual physical-table qualification.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadClosedAsync_AClosedReader_CannotBypassItsOwnPostReadTableQualification(
        string target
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var read = await ReadClosedAsync(scope, context, cancellationToken);
        var error = await Record.ExceptionAsync(async () =>
            await scope.EstablishRollbackMarkerAsync(read, cancellationToken));

        // Assert
        try
        {
            Assert.IsType<GraphMutationRejectedException>(error);
            Assert.False(facts.ProtectionEstablished);
            Assert.False(facts.MarkerCreationAttempted);
            Assert.False(facts.HasQualifiedRollbackMarker);
            Assert.False(facts.EffectsMayHaveDispatched);
        }
        finally
        {
            // WHY: This control deliberately leaves its closed producer uncompleted. Assert
            // rejection before returning that exact abandoned owner for scope compensation.
            var primary = error ?? new InvalidOperationException("Close the unqualified marker control.");
            primary = await MySqlGraphMutationCleanup.DisposeAsync(facts, read, primary) ?? primary;
            await scope.CompensateAsync(primary, cancellationToken);

            // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and
            // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
            // the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            await host.RollbackAsync(cancellationToken);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A qualified receipt is consumed once; retry cannot issue metadata or marker work again.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadClosedAsync_ACompletedReadReceipt_CannotBeReplayedOrRepeatNativeQualification(
        string target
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var read = await ReadClosedAsync(scope, context, cancellationToken);
        await read.CompleteAsync(cancellationToken);
        var beforeReplay = database.Probe.Commands.Count;
        var replay = await Record.ExceptionAsync(async () => await read.CompleteAsync(cancellationToken));
        var afterReplay = database.Probe.Commands.Count;
        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(replay);
        Assert.Equal(beforeReplay, afterReplay);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains the actual scope while fresh qualification of another protected table is suspended.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_SuspendedTableQualification_CannotReleaseGatesOrAdmitAnEarlierReadyMarkerEffect(
        string target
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

        var suspended = new SuspendedTableFacts();
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeNode))
            ?? throw new InvalidOperationException("The second actual source table is absent.");

        var key = metadata.FindProperty(nameof(NativeNode.StorageId))
            ?? throw new InvalidOperationException("The actual second-table locator is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var pending = Record
            .ExceptionAsync(async () =>
            {
                var read = await ReadClosedAsync(

                    // WHY: This probe races disposal against a pending read and joins every actor before final
                    // resource teardown.
                    // ReSharper disable once AccessToDisposedClosure
                    scope,
                    table,
                    new Dictionary<IProperty, object?> { [key] = 999L },
                    cancellationToken);

                suspended.Armed = true;
                await read.CompleteAsync(cancellationToken);
            })
            .AsTask();

        await suspended.Entered.Task.WaitAsync(cancellationToken);
        var disposal = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            // WHY: The Act phase deliberately closes scope before .AsTask(); and the subsequent native-state/cleanup
            // assertions; the using declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await scope.DisposeAsync())
            .AsTask();

        var effect = Record
            .ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(

                // WHY: This probe races disposal against a pending read and joins every actor before final resource
                // teardown.
                // ReSharper disable once AccessToDisposedClosure
                scope.Lease,
                execution,
                "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
                null,
                cancellationToken))
            .AsTask();

        var disposalCompleted = disposal.IsCompleted;
        var effectCompleted = effect.IsCompleted;
        var gatesReleased = facts.GatesReleased;
        suspended.Release.TrySetResult(true);
        var metadataFailure = await pending;
        var disposalFailure = await disposal;
        var effectFailure = await effect;

        if (metadataFailure is null
            && !facts.GatesReleased)
        {
            await scope.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(disposalCompleted);
        Assert.True(effectCompleted);
        Assert.False(gatesReleased);
        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.IsType<GraphMutationRejectedException>(effectFailure);
        Assert.Null(metadataFailure);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task ProtectAsync(
        MySqlGraphMutationScope scope,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var completed = await ReadClosedAsync(scope, context, cancellationToken);
        await completed.CompleteAsync(cancellationToken);
    }

    private static async Task<MySqlGraphNativeProtectionRead> ReadClosedAsync(
        MySqlGraphMutationScope scope,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The native instance table is not mapped.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native identity is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        return await ReadClosedAsync(
            scope,
            table,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);
    }

    private static async Task<MySqlGraphNativeProtectionRead> ReadClosedAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphNativeProtectionRead? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                null,
                values,
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                scope.Execution.AcquireTransition();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup.DisposeAsync(scope.Boundary, read, failure);
        GraphReadCleanup.Throw(failure);

        return read ?? throw new InvalidOperationException("The actual table reader was not created.");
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

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<int> ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed class Faults
        : DbCommandInterceptor, IDbTransactionInterceptor
    {
        private readonly DataTable _fake;
        private readonly string _mode;
        private readonly Exception _primary;

        public Faults(
            string mode,
            Exception primary,
            DataTable fake
        )
        {
            _mode = mode;
            _primary = primary;
            _fake = fake;
        }

        internal int CreatingCalls { get; private set; }
        internal int CreatedCalls { get; private set; }
        internal int WrappedReaders { get; private set; }

        /// <inheritdoc />
        public ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        )
        {
            CreatingCalls++;

            if (_mode == "throw-creating")
            {
                throw _primary;
            }

            return ValueTask.FromResult(
                _mode == "suppress-create"
                    ? InterceptionResult.Suppress()
                    : result);
        }

        /// <inheritdoc />
        public Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken
        )
        {
            CreatedCalls++;

            if (_mode == "throw-created")
            {
                throw _primary;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_mode == "rewrite-initialized"
                && result.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal))
            {
                result.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal))
            {
                if (_mode == "rewrite-read")
                {
                    command.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
                }

                if (_mode == "throw-read")
                {
                    throw _primary;
                }

                if (_mode == "suppress-read")
                {
                    return ValueTask.FromResult(
                        InterceptionResult<DbDataReader>.SuppressWithResult(
                            _fake.CreateDataReader()));
                }
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal)
                && _mode is "wrap-read" or "dispose-read")
            {
                WrappedReaders++;

                return ValueTask.FromResult<DbDataReader>(
                    new Reader(
                        result,
                        _mode == "dispose-read"
                            ? _primary
                            : null));
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class Suspended : DbTransactionInterceptor
    {
        private readonly bool _afterCreated;

        public Suspended(
            bool afterCreated
        )
        {
            _afterCreated = afterCreated;
        }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_afterCreated)
            {
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        /// <inheritdoc />
        public override async Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (_afterCreated)
            {
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }
        }
    }

    private sealed class SuspendedTableFacts : DbCommandInterceptor
    {
        internal bool Armed { get; set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
            {
                Armed = false;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    private sealed class Reader : DbDataReader
    {
        private readonly Exception? _disposalFailure;
        private readonly DbDataReader _inner;

        public Reader(
            DbDataReader inner,
            Exception? disposalFailure
        )
        {
            _inner = inner;
            _disposalFailure = disposalFailure;
        }

        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => _inner[ordinal];

        public override object this[
            string name
        ] => _inner[name];

        public override bool Read() => _inner.Read();

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => _inner.ReadAsync(cancellationToken);

        public override bool NextResult() => _inner.NextResult();

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => _inner.NextResultAsync(cancellationToken);

        public override bool GetBoolean(
            int ordinal
        ) => _inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => _inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => _inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _inner.GetDouble(ordinal);

        public override Type GetFieldType(
            int ordinal
        ) => _inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => _inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => _inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => _inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => _inner.IsDBNull(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)_inner).GetEnumerator();

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await _inner.DisposeAsync();

                if (_disposalFailure is not null)
                {
                    throw _disposalFailure;
                }
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }
}
