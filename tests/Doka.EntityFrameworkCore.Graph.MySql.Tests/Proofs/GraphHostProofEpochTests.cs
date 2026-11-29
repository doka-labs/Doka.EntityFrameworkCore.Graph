namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native lifecycle observations without claiming proof freshness or save permission.</summary>
public sealed class GraphHostProofEpochTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostProofEpochTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> ExecutionModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> CompletionModes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> LoggerGates
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ReaderModes
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "sync");
                cases.Add(target.Alias, "async-complete");
                cases.Add(target.Alias, "async-pending");
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_EmptyModelIndex_DoesNotCreateANativeEpoch(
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
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(authority);
        Assert.Null(MySqlGraphSessionLease.PeekAuthority(connection));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExecutionModes))]
    public async Task BeginTransactionAsync_SelectedFirstBegin_IsObservedBeforeAnyTypedGraphAccess(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = asynchronous
            ? await context.Database.BeginTransactionAsync(cancellationToken)

            // WHY: The theory independently qualifies synchronous transaction-birth callbacks.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : context.Database.BeginTransaction();

        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        var beforeCompletion = authority?.IsRetired;

        if (asynchronous)
        {
            await host.RollbackAsync(cancellationToken);
        }
        else
        {
            // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            host.Rollback();
        }

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.True(actual.ObservedEfBirth);
        Assert.False(beforeCompletion);
        Assert.Same(host.GetDbTransaction(), actual.Transaction);
        Assert.True(actual.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UseTransactionAsync_RawNativeAttachment_StaysUnknownAcrossCompatibleEfWrappers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(cancellationToken);

        // Act
        await using var first = await context.Database.UseTransactionAsync(native, cancellationToken);
        var original = MySqlGraphSessionLease.PeekAuthority(connection);

        // WHY: Ending first precedes the next host-wrapper/context/visibility action (await using var replacement =
        // await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition is
        // part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await first!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var repeated = MySqlGraphSessionLease.PeekAuthority(connection);
        await replacement!.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        Assert.Same(actual, repeated);
        Assert.False(actual.ObservedEfBirth);
        Assert.True(actual.IsRetired);
        Assert.Same(native, actual.Transaction);
        Assert.NotSame(first, replacement);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExecutionModes))]
    public async Task BeginTransactionAsync_FinalBridge_PreservesPriorHostCallbacksAndObservesActualSuppression(
        string target,
        bool suppress
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var observer = new HostBeginObserver();
        await using var context = CreateContext(database, observer);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = suppress
            ? await connection.BeginTransactionAsync(cancellationToken)
            : null;

        observer.Replacement = native;

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.Equal(!suppress, actual.ObservedEfBirth);
        Assert.Equal(1, observer.Starts);
        Assert.Equal(1, observer.Started);
        Assert.True(actual.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_ALaterHostTransactionCallback_LeavesBirthUnknown(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var observer = new HostBeginObserver();
        await using var context = CreateContext(database, observer, trailing: true);
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.False(actual.ObservedEfBirth);
        Assert.Equal(1, observer.Starts);
        Assert.Equal(1, observer.Started);
        Assert.True(actual.IsRetired);
    }

    [Theory]
    [MemberData(nameof(CompletionModes))]
    public async Task CommitAsync_WholeHostCompletion_IsRejectedBeforeIoWhileTheFrameRemainsLive(
        string target,
        bool commit,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.Database.GetDbConnection();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (asynchronous)
            {
                if (commit)
                {
                    await host.CommitAsync(cancellationToken);
                }
                else
                {
                    await host.RollbackAsync(cancellationToken);
                }
            }
            else if (commit)
            {
                // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                host.Commit();
            }
            else
            {
                // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                host.Rollback();
            }
        });

        await frame.CompensateAsync(error!, CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before var stillActive = facts.FinalTransactionActive; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var stillActive = facts.FinalTransactionActive;
        await host.RollbackAsync(cancellationToken);

        // Assert
        var primary = Assert.IsType<GraphQueryException>(error);
        Assert.Equal(GraphQueryFailureReason.SessionChanged, primary.Reason);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(stillActive);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .IsRetired);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ATaggedGraphDuplicate_KeepsItsNativeEpochForActualCurrentReread(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection());
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        const string insert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)";
        facts.RecordPossibleEffect();
        await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken);
        long? found = null;

        // Act
        var duplicate = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken));

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            "SELECT `Id` FROM `NativeGraphs` WHERE `Id`=7",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                found = reader.DbDataReader.GetInt64(0);
            }
        }

        frame.Validate(cancellationToken);
        var retiredBeforeCompletion = authority?.IsRetired;
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(duplicate)
                .Number);

        Assert.Equal(7, found);
        Assert.False(retiredBeforeCompletion);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(facts.PrimaryFailure);
        Assert.Null(GraphFailures.Inspect(duplicate));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AnExplicitChildLoan_RetainsTheParentGateAndReleasesOnlyItsActualRental(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var childHost = await child.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        var childRental = GraphContextRental.Capture(child, child.Model);
        using var participant = authority.Join(frame.Lease, childRental);
        var state = child.GetService<GraphHostProofScopeState>();
        state.BindNativeParticipation(participant);
        var nativeFrame = frame.NativeFrame!;
        using var first = nativeFrame.BeginEfChild(participant);

        // Act
        var effectsBeforeAnyChildCommand = facts.EffectsMayHaveDispatched;
        var blockedDuringFirst = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(
                childRental,
                execution,
                child.GetService<IRelationalConnection>()
                    .CurrentTransaction,
                cancellationToken));

        await child.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);

        // WHY: The Act phase deliberately closes first before using var second =
        // nativeFrame.BeginEfChild(participant); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        using var second = nativeFrame.BeginEfChild(participant);

        // WHY: The Act phase deliberately closes first before var blockedDuringSecond = await
        // Record.ExceptionAsync(async () => and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        var blockedDuringSecond = await Record.ExceptionAsync(async () =>
            await MySqlGraphSessionLease.OpenAsync(
                childRental,
                execution,
                child.GetService<IRelationalConnection>()
                    .CurrentTransaction,
                cancellationToken));

        // WHY: Release second before the following parent proof/frame finalization
        // (state.ReleaseNativeParticipation(participant);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        state.ReleaseNativeParticipation(participant);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await using var after = await
        // MySqlGraphSessionLease.OpenAsync( and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await using var after = await MySqlGraphSessionLease.OpenAsync(
            childRental,
            execution,
            child.GetService<IRelationalConnection>()
                .CurrentTransaction,
            cancellationToken);

        after.ValidateNativeTransaction();

        // WHY: The Act phase deliberately closes after before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await after.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(effectsBeforeAnyChildCommand);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(blockedDuringFirst)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(blockedDuringSecond)
                .Reason);

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackAsync_An_EmptyIndexContextStillRetiresAnExistingSharedNativeEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.Database.GetDbConnection();
        var original = MySqlGraphSessionLease.PeekAuthority(connection);
        var completingOptions = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(completingOptions, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(completingOptions);

        // WHY: The database fixture is selected. Its CreateContext would reuse that selection
        // instead of exercising completion from the genuinely different unselected Host model.
        await using var completing = new NativeContext(completingOptions.Options)
        {
            Configuration = NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(completing);
        completing.Database.SetDbConnection(connection, contextOwnsConnection: false);
        await using var attached = await completing.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

        var empty = completing.GetService<GraphHostProofScopeState>()
            .Index.IsEmpty;

        // Act
        await attached!.RollbackAsync(cancellationToken);
        var after = MySqlGraphSessionLease.PeekAuthority(connection);

        // Assert
        Assert.True(empty);
        var authority = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        Assert.Same(authority, after);
        Assert.True(authority.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackAsync_ANewTransactionOnTheSame_OpenSessionHasADistinctNativeEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        var serverThread = connection.ServerThread;
        await using var first = await context.Database.BeginTransactionAsync(cancellationToken);
        var original = MySqlGraphSessionLease.PeekAuthority(connection);

        // Act
        await first.RollbackAsync(cancellationToken);

        // WHY: Ending first precedes the next host-wrapper/context/visibility action (await using var second = await
        // context.Database.BeginTransactionAsync(cancellationToken);); this native identity transition is part of the
        // assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await first.DisposeAsync();
        await using var second = await context.Database.BeginTransactionAsync(cancellationToken);
        var next = MySqlGraphSessionLease.PeekAuthority(connection);
        var unchangedThread = connection.ServerThread;
        var liveBeforeAbort = next?.IsRetired;
        await second.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(serverThread, unchangedThread);
        var oldEpoch = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        var newEpoch = Assert.IsType<MySqlGraphHostProofAuthority>(next);
        Assert.NotSame(oldEpoch, newEpoch);
        Assert.NotSame(oldEpoch.Transaction, newEpoch.Transaction);
        Assert.True(oldEpoch.IsRetired);
        Assert.False(liveBeforeAbort);
        Assert.True(newEpoch.ObservedEfBirth);
        Assert.True(newEpoch.IsRetired);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackToSavepointAsync_UnknownHostSavepointRollback_TaintsTheEpochWithoutClaimingCompletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection());
        await host.CreateSavepointAsync("host_owned_epoch_point", cancellationToken);

        // Act
        await host.RollbackToSavepointAsync("host_owned_epoch_point", cancellationToken);
        var afterRollback = authority?.IsRetired;
        await host.ReleaseSavepointAsync("host_owned_epoch_point", cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(afterRollback);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .IsRetired);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveMarker_AStaleMarkerObservation_CannotUnmarkANewActualMarkerInvocation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var observation = frame.NativeFrame!;
        var first = observation.ObserveMarker();
        await host.CreateSavepointAsync("graph_owned_epoch_point", cancellationToken);
        first.Dispose();

        // Act
        using var current = observation.ObserveMarker();
        first.Dispose();
        await host.RollbackToSavepointAsync("graph_owned_epoch_point", cancellationToken);
        await host.ReleaseSavepointAsync("graph_owned_epoch_point", cancellationToken);

        // WHY: Release current before the following parent proof/frame finalization (var validation =
        // Record.Exception(() => frame.Validate(cancellationToken));); otherwise retained child ownership changes the
        // tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var validation = Record.Exception(() => frame.Validate(cancellationToken));
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(validation);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExecutionModes))]
    public async Task ExecuteAsync_TheActualNativeEfExecutor_KeepsSwallowedSavepointFailuresInOrder(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var faults = new SavepointCleanupFaults();
        await using var context = CreateContext(database, faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        using var participant = authority.Join(frame.Lease, GraphContextRental.Capture(context, context.Model));
        using var loan = frame.NativeFrame!.BeginEfChild(participant);
        context.Add(new NativeGraphInstance { Id = 7 });
        var services = context.GetInfrastructure();
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entries = adapter
            .Entries
            .Where(entry => entry.EntityState is EntityState.Added)
            .ToList();

        var preparer = GraphHostProofServiceRegistration
            .Original<ICommandBatchPreparer>(services);

        var executor = GraphHostProofServiceRegistration
            .Original<IBatchExecutor>(services);

        var batches = preparer.BatchCommands(entries, adapter);
        var connection = context.GetService<IRelationalConnection>();
        faults.Armed = true;

        // Act
        // WHY: This exercises the preserved real EF executor's native cleanup protocol, not the
        // selected SaveChanges admission path. No test owner or plan grants productive save permission.
        var primary = await Record.ExceptionAsync(async () =>
        {
            if (asynchronous)
            {
                await executor.ExecuteAsync(batches, connection, cancellationToken);
            }
            else
            {
                // WHY: The theory independently qualifies the synchronous EF batch-execution authority path.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                executor.Execute(batches, connection);
            }
        });

        // WHY: Release loan before the following parent proof/frame finalization (await
        // frame.CompensateAsync(primary!, CancellationToken.None);); otherwise retained child ownership changes the
        // tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        loan.Dispose();
        await frame.CompensateAsync(primary!, CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await preparer.ResetStateAsync(cancellationToken); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await preparer.ResetStateAsync(cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // Assert
        var update = Assert.IsType<DbUpdateException>(primary);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(update.InnerException)
                .Number);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Collection(
            facts.CleanupFailures,
            failure => Assert.Same(faults.RollbackFailure, failure),
            failure => Assert.Same(faults.ReleaseFailure, failure));

        Assert.True(faults.RollbackObserved);
        Assert.True(faults.ReleaseObserved);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.GatesReleased);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Null(GraphFailures.Inspect(update));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CloseConnectionAsync_ActualEfConnection_CloseRetiresTheExistingEpochAndRejectsItsMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            GraphContextRental.Capture(context, context.Model),
            execution,
            host,
            cancellationToken);

        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        using var membership = authority.Join(lease, GraphContextRental.Capture(context, context.Model));

        // WHY: The explicit release of lease creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await
        // context.Database.CloseConnectionAsync();); this native identity transition is part of the assertion, while
        // using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Act
        await context.Database.CloseConnectionAsync();
        var rejected = Record.Exception(membership.Validate);
        var state = context.Database.GetDbConnection()
            .State;

        // Assert
        Assert.True(authority.IsRetired);
        Assert.Equal(ConnectionState.Closed, state);
        Assert.IsType<GraphQueryException>(rejected);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Join_Rental_JoinRejectsADifferentNativeConnectionBeforeAnyChildCommand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var foreign = CreateContext(database);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        var foreignRental = GraphContextRental.Capture(foreign, foreign.Model);
        using var observations = database.Probe.Observe();

        // Act
        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var rejected = Record.Exception(() => authority.Join(lease, foreignRental));
        var commands = database.Probe.Commands;

        // WHY: The Act phase deliberately closes lease before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(rejected)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_Pool_ReturnDetachesTheOldParticipationBeforeTheSameContextIsRentedAgain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var options = new DbContextOptionsBuilder<PoolEpochContext>();
        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        var pool = new PooledDbContextFactory<PoolEpochContext>(options.Options, 1);
        var original = await pool.CreateDbContextAsync(cancellationToken);
        database.TrackContext(original);
        var originalRental = GraphContextRental.Capture(original, original.Model);
        await using var host = await original.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            originalRental,
            execution,
            host,
            cancellationToken);

        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        var oldParticipation = authority.Join(lease, originalRental);
        original
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(oldParticipation);

        // WHY: The Act phase deliberately closes lease before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await original.DisposeAsync(););
        // this native identity transition is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Act
        await original.DisposeAsync();
        await using var rented = await pool.CreateDbContextAsync(cancellationToken);
        var oldRentalError = Record.Exception(originalRental.Validate);
        var oldParticipationError = Record.Exception(oldParticipation.Validate);
        await using var nextHost = await rented.Database.BeginTransactionAsync(cancellationToken);
        var nextRental = GraphContextRental.Capture(rented, rented.Model);
        await using var nextLease = await MySqlGraphSessionLease.OpenAsync(
            nextRental,
            execution,
            nextHost,
            cancellationToken);

        var nextAuthority = MySqlGraphSessionLease.PeekAuthority(nextLease.NativeConnection)!;
        using var nextParticipation = nextAuthority.Join(nextLease, nextRental);
        rented
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(nextParticipation);

        oldParticipation.Dispose();
        var nextValidation = Record.Exception(nextParticipation.Validate);
        rented
            .GetService<GraphHostProofScopeState>()
            .ReleaseNativeParticipation(nextParticipation);

        // WHY: The Act phase deliberately closes nextLease before await nextHost.RollbackAsync(cancellationToken);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await nextLease.DisposeAsync();
        await nextHost.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(original, rented);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(oldRentalError)
                .Code);

        Assert.Equal(
            nameof(MySqlGraphHostProofAuthority.Participation),
            Assert.IsType<ObjectDisposedException>(oldParticipationError)
                .ObjectName);

        Assert.Null(nextValidation);
        Assert.NotSame(authority, nextAuthority);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Run_CompletionRejectionBetweenChildValidationAndPublication_PreventsTheLoan(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var deadline = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ModelReadBarrierContext>();
        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        await using var child = new ModelReadBarrierContext(options.Options);
        database.TrackContext(child);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var childHost = await child.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        using var membership = authority.Join(frame.Lease, GraphContextRental.Capture(child, child.Model));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        child.BeforeModelRead = () =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                reached.TrySetResult();
                released
                    .Task

                    // WHY: The model-read barrier is released and its worker joined before the captured owners are
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    .WaitAsync(deadline.Token)
                    .GetAwaiter()
                    .GetResult();
            }
        };

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        // ReSharper disable JoinDeclarationAndInitializer
        Exception? completion;
        Exception? loanFailure;

        // ReSharper restore JoinDeclarationAndInitializer

        // Act
        var pending = Task.Run(
            () => Record.Exception(() =>
            {
                // WHY: The model-read barrier is released and its worker joined before the captured owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                using var loan = frame.NativeFrame!.BeginEfChild(

                    // WHY: The worker is released and joined before this membership loan is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    membership);
            }),
            deadline.Token);

        try
        {
            await reached.Task.WaitAsync(deadline.Token);
            completion = await Record.ExceptionAsync(() => host.CommitAsync(cancellationToken));
        }
        finally
        {
            released.TrySetResult();
        }

        loanFailure = await pending.WaitAsync(deadline.Token);
        child.BeforeModelRead = null;
        await frame.CompensateAsync(
            completion ?? new InvalidOperationException("Completion unexpectedly succeeded."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(completion);
        Assert.Same(completion, loanFailure);
        Assert.Same(completion, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ANestedHostFault_CannotBorrowTheOuterGraphDispatchIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new ReenteringHostFault();
        await using var context = CreateContext(database, interceptor);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        facts.RecordPossibleEffect();
        long? originalRows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteAsync(
                frame.Lease,
                execution,
                ReenteringHostFault.GraphInsert,
                null,
                cancellationToken));

        await using (var reader = await MySqlGraphCommand.ReadCleanupAsync(
            frame.Lease,
            "SELECT COUNT(*) FROM `NativeGraphs`",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                originalRows = reader.DbDataReader.GetInt64(0);
            }
        }

        var retiredBeforeCompensation = authority.IsRetired;
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The nested Host fault was ignored."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.True(retiredBeforeCompensation);
        Assert.Equal(0, originalRows);
        Assert.Same(error, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(interceptor.Swallowed!));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(LoggerGates))]
    public async Task ExecuteAsync_NativeLoggerCreationAndExecutionGates_RemainAuthoritativeForOwnedDispatch(
        string target,
        bool creation,
        bool executionLogging
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var created = CreateLoggedContext(database, creation, executionLogging);
        await using var provider = created.Provider;
        await using var context = created.Context;
        var gate = created.Gate;
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        const string insert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)";
        facts.RecordPossibleEffect();
        await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken);
        var nativeLogger = context.GetService<IRelationalCommandDiagnosticsLogger>();
        var wrapper = frame.Lease.CommandDiagnostics;
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        gate.Calls.Clear();
        long? found = null;

        // Act
        var duplicate = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken));

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            "SELECT `Id` FROM `NativeGraphs` WHERE `Id`=7",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                found = reader.DbDataReader.GetInt64(0);
            }
        }

        var calls = gate.Calls.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var stillCurrent = !authority.IsRetired;
        var sameWrapper = ReferenceEquals(wrapper, frame.Lease.CommandDiagnostics);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(duplicate)
                .Number);

        Assert.Equal(7, found);
        Assert.True(stillCurrent);
        Assert.Equal(creation, calls.GetValueOrDefault("CommandCreating") > 0);
        Assert.Equal(executionLogging, calls.GetValueOrDefault("CommandNonQueryExecutingAsync") > 0);
        Assert.True(calls.GetValueOrDefault("CommandErrorAsync") > 0);
        Assert.Same(nativeLogger.Options, wrapper.Options);
        Assert.Same(nativeLogger.Logger, wrapper.Logger);
        Assert.Same(nativeLogger.Interceptors, wrapper.Interceptors);
        Assert.False(nativeLogger.Options.IsSensitiveDataLoggingEnabled);
        Assert.True(sameWrapper);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ReentryFromCreationCallbacks_IsRejectedWhenExecutionLoggingIsDisabled(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new CreationReenteringHostFault();
        var created = CreateLoggedContext(database, true, false, interceptor);
        await using var provider = created.Provider;
        await using var context = created.Context;
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        facts.RecordPossibleEffect();
        long? originalRows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphCommand.ExecuteAsync(
                frame.Lease,
                execution,
                ReenteringHostFault.GraphInsert,
                null,
                cancellationToken));

        await using (var reader = await MySqlGraphCommand.ReadCleanupAsync(
            frame.Lease,
            "SELECT COUNT(*) FROM `NativeGraphs`",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                originalRows = reader.DbDataReader.GetInt64(0);
            }
        }

        var retired = authority.IsRetired;
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("Creation reentry was ignored."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, originalRows);
        Assert.True(retired);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves the actual scoped logger under a private key and changes only test logging gates.</summary>
    private static (LoggerEpochContext Context, ServiceProvider Provider, CommandLoggerGate Gate) CreateLoggedContext(
        NativeDatabase database,
        bool creation,
        bool execution,
        IInterceptor? host = null
    )
    {
        using var routing = database.CreateContext();
        var options = new DbContextOptionsBuilder<LoggerEpochContext>();

        if (host is not null)
        {
            options.AddInterceptors(host);
        }

        options.UseMySql(
            routing.Database.GetConnectionString()!,
            database.Target.NativeVersion,
            native => native.UseGraphs());

        options.AddInterceptors(database.Probe);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        // WHY: EF requires singleton interceptors in the external provider rather than options
        // when UseInternalServiceProvider is used. Keep the same actual materialization observer.
        services.AddSingleton<IInterceptor>(NativeCommandProbe.SharedMaterialization);
        var original = services.Single(descriptor => !descriptor.IsKeyedService
            && descriptor.ServiceType == typeof(IRelationalCommandDiagnosticsLogger));

        if (original.Lifetime is not ServiceLifetime.Scoped)
        {
            throw new InvalidOperationException("The actual native command logger must remain scoped.");
        }

        var key = new object();
        services.Remove(original);
        services.Add(
            original.ImplementationType is { } type
                ? ServiceDescriptor.DescribeKeyed(original.ServiceType, key, type, original.Lifetime)
                : ServiceDescriptor.DescribeKeyed(
                    original.ServiceType,
                    key,
                    (scope, _) => original.ImplementationFactory!(scope),
                    original.Lifetime));

        services.AddScoped<IRelationalCommandDiagnosticsLogger>(scope =>
        {
            var proxy = DispatchProxy.Create<IRelationalCommandDiagnosticsLogger, CommandLoggerGate>();

            // WHY: DispatchProxy.Create returns a generated subtype of CommandLoggerGate.
            // ReSharper disable once SuspiciousTypeConversion.Global
            var gate = (CommandLoggerGate)proxy;
            gate.Inner = scope.GetRequiredKeyedService<IRelationalCommandDiagnosticsLogger>(key);
            gate.Creation = creation;
            gate.Execution = execution;

            return proxy;
        });

        ((IDbContextOptionsExtension)options.Options.FindExtension<GraphOptionsExtension>()!).ApplyServices(services);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        options.UseInternalServiceProvider(provider);
        var context = new LoggerEpochContext(options.Options);
        database.TrackContext(context);

        // WHY: Native fault observation preserves this test gate as its exact scoped original.
        // Follow that explicit composition contract; never bypass arbitrary logger layers or errors.
        var diagnostics = Assert.IsType<IGraphHostProofCommandDiagnostics>(
            context.GetService<IRelationalCommandDiagnosticsLogger>(),
            exactMatch: false);

        var actual = Assert.IsType<CommandLoggerGate>(diagnostics.Original, exactMatch: false);
        var scopedServices = context.GetInfrastructure();
        Assert.Same(
            actual,
            GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(scopedServices));

        Assert.Same(scopedServices.GetRequiredKeyedService<IRelationalCommandDiagnosticsLogger>(key), actual.Inner);

        return (context, provider, actual);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_RejectedReaderCreation_ReleasesOnlyItsExtraEFOpenReference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new CreationReenteringHostFault { Trigger = "SELECT 7 AS `OuterEpochReader`" };
        var created = CreateLoggedContext(database, true, false, interceptor);
        await using var provider = created.Provider;
        await using var context = created.Context;
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var native = context.Database.GetDbConnection();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphCommand.ReadAsync(
                frame.Lease,
                execution,
                interceptor.Trigger,
                null,
                cancellationToken);
        });

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("Reader creation unexpectedly succeeded."),
            CancellationToken.None);

        // WHY: The Act phase deliberately closes frame before var hostStillOwned = native.State; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var hostStillOwned = native.State;
        var hostTransactionStillActive = facts.FinalTransactionActive;
        await host.RollbackAsync(cancellationToken);
        var afterHostAbort = native.State;

        // WHY: Preserve the old leak's state before test cleanup, then release that single leaked
        // reference so its negative probe does not leave the shared fixture connection open.
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.IsType<GraphQueryException>(error);
        Assert.Equal(ConnectionState.Open, hostStillOwned);
        Assert.True(hostTransactionStillActive);
        Assert.Equal(ConnectionState.Closed, afterHostAbort);
        Assert.Same(error, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ReaderModes))]
    public async Task ObserveGraphDispatch_ARejectedTransferredReader_IsDisposedOnceBeforeTheOriginalFailureEscapes(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        using var interceptor = new SuppressingHostReader(mode);
        await using var context = CreateContext(database, interceptor);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        interceptor.Other = child;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (mode is "sync")
            {
                using var dispatch = authority.ObserveGraphDispatch(frame.Lease, false);
                var (command, values) = MySqlGraphCommand.Create(frame.Lease, SuppressingHostReader.Trigger);

                // WHY: The sync profile must transfer and reject the actual synchronous Host reader.
                // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                // WHY: This explicit sync profile must retain synchronous reader cleanup and fault transfer.
                // ReSharper disable once UseAwaitUsing
                using var unexpected = command.ExecuteReader(values);
            }
            else
            {
                await using var unexpected = await MySqlGraphCommand.ReadAsync(
                    frame.Lease,
                    execution,
                    SuppressingHostReader.Trigger,
                    null,
                    cancellationToken);
            }
        });

        var transferred = interceptor.Transferred;
        var attemptsBeforeTestCleanup = transferred?.DisposeAttempts;
        var closedBeforeTestCleanup = transferred?.IsClosed;

        if (transferred is { IsClosed: false })
        {
            try
            {
                // WHY: The test owns this leaked synchronous reader and must observe its exact synchronous cleanup
                // failure.
                // ReSharper disable once MethodHasAsyncOverload
                transferred.Dispose();
            }
            catch (Exception cleanup) when (ReferenceEquals(cleanup, transferred.CleanupFailure))
            {
                // WHY: Snapshot the old production leak first; only the test then owns this known
                // injected disposal failure while recovering its genuine native reader for fixture cleanup.
            }
        }

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The transferred reader was returned."),
            CancellationToken.None);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(interceptor.Swallowed)
                .Number);

        Assert.IsType<GraphQueryException>(error);
        Assert.Equal(1, attemptsBeforeTestCleanup);
        Assert.True(closedBeforeTestCleanup);
        Assert.Same(error, facts.PrimaryFailure);
        var cleanupFailure = Assert.Single(facts.CleanupFailures);
        Assert.Same(
            Assert.IsType<TransferredReader>(transferred)
                .CleanupFailure,
            cleanupFailure);

        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(error));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_NormalBorrowingContextDisposal_DetachesOnlyItsNativeParticipation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        var rental = GraphContextRental.Capture(context, context.Model);
        var childRental = GraphContextRental.Capture(child, child.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        var old = authority.Join(lease, childRental);
        child
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(old);

        // WHY: The Act phase deliberately closes lease before await child.DisposeAsync(); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();

        // Act
        // WHY: Ending child precedes the next host-wrapper/context/visibility action (var detached =
        // Record.Exception(old.Validate);); this native identity transition is part of the assertion, while using
        // remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await child.DisposeAsync();
        var detached = Record.Exception(old.Validate);
        var parentStillCurrent = !authority.IsRetired;
        await using var next = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        using var parent = authority.Join(next, rental);
        old.Dispose();
        var parentValidation = Record.Exception(parent.Validate);

        // WHY: The Act phase deliberately closes next before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await next.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            nameof(MySqlGraphHostProofAuthority.Participation),
            Assert.IsType<ObjectDisposedException>(detached)
                .ObjectName);

        Assert.True(parentStillCurrent);
        Assert.Null(parentValidation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AnActualNativeAbort_RetiresTheEpochFromFreshActivityNotItsErrorNumber(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await context.Database.OpenConnectionAsync(cancellationToken);
        if (database.Target.IsMariaDb)
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION innodb_snapshot_isolation = ON", cancellationToken);
        }
        else
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`,`Payload`)
            VALUES (1,7,1,0,1,'before')
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        string? before = null;

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            "SELECT `Payload` FROM `NativeNodes` WHERE `StorageId`=1",
            null,
            cancellationToken))
        {
            if (await reader.DbDataReader.ReadAsync(cancellationToken))
            {
                before = reader.DbDataReader.GetString(0);
            }
        }

        await using var writer = database.CreateContext();
        var affected = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload`='after' WHERE `StorageId`=1",
            cancellationToken);

        // Act
        var error = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () =>
            {
                await using var reader = await MySqlGraphCommand.ReadAsync(
                    frame.Lease,
                    execution,
                    "SELECT `Payload` FROM `NativeNodes` WHERE `StorageId`=1 FOR UPDATE",
                    null,
                    cancellationToken);

                await reader.DbDataReader.ReadAsync(cancellationToken);
            })
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                writer,
                async (sql, callbackCancellationToken) =>
                {
                    _ = await MySqlGraphCommand.ExecuteAsync(
                        frame.Lease,
                        execution,
                        sql,
                        null,
                        callbackCancellationToken);
                },
                cancellationToken);

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The expected native abort did not occur."),
            CancellationToken.None);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (var retiredAfterFreshProbe = authority.IsRetired;); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retiredAfterFreshProbe = authority.IsRetired;

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await
        // context.Database.CloseConnectionAsync();); this native identity transition is part of the assertion, while
        // using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal("before", before);
        Assert.Equal(1, affected);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.True(retiredAfterFreshProbe);
        Assert.Same(error, facts.PrimaryFailure);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.False(facts.MarkerRolledBack);
        Assert.Collection(
            facts.CleanupFailures,
            cleanup => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanup)
                    .Number),
            cleanup => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanup)
                    .Number));

        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(error));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_RawNativeTransactionDisposal_IsRejectedAndRetiresOnTheNextActualUse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var native = host.GetDbTransaction();
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        using var participation = authority.Join(lease, rental);

        // WHY: The explicit release of lease creates the expired/released-owner state tested by the following
        // operation (await native.DisposeAsync();); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();

        // Act
        // WHY: Raw ADO disposal has no public EF transaction-disposed callback. The next actual
        // use must validate native identity instead of claiming an immediate notification.
        await native.DisposeAsync();
        var retiredBeforeUse = authority.IsRetired;
        using var observations = database.Probe.Observe();
        var rejection = Record.Exception(participation.Validate);
        var commands = database.Probe.Commands;
        var retiredAfterUse = authority.IsRetired;

        // WHY: Ending host precedes the next host-wrapper/context/visibility action
        // (Assert.False(retiredBeforeUse);); this native identity transition is part of the assertion, while using
        // remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Assert
        Assert.False(retiredBeforeUse);
        Assert.IsType<GraphQueryException>(rejection);
        Assert.True(retiredAfterUse);
        Assert.Empty(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Selects lifecycle observation through the existing declaration without claiming readiness.</summary>
    private static void ConfigureSelected(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.PrivateInstanceProofs(proof =>
            proof
                .Version()
                .ToTable("EpochInstanceProofs")));
    }

    /// <summary>Places the final bridge around Host callbacks while retaining native services.</summary>
    private static NativeContext CreateContext(
        NativeDatabase database,
        IInterceptor? host = null,
        bool trailing = false
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();

        if (!trailing
            && host is not null)
        {
            options.AddInterceptors(host);
        }

        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);

        if (trailing && host is not null)
        {
            options.AddInterceptors(host);
        }

        var context = new NativeContext(options.Options)
        {
            Configuration = ConfigureSelected,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    /// <summary>Uses the selected model without adding a model-cache replacement to its external provider.</summary>
    public sealed class LoggerEpochContext : DbContext
    {
        public LoggerEpochContext(
            DbContextOptions<LoggerEpochContext> options
        )
            : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Overrides only native logger gates while forwarding its actual interface calls in tests.</summary>
    public class CommandLoggerGate : DispatchProxy
    {
        internal IRelationalCommandDiagnosticsLogger Inner
        {
            get => field ?? throw new InvalidOperationException("The native logger proxy has not been initialized.");
            set;
        }

        internal bool Creation { get; set; }
        internal bool Execution { get; set; }
        internal Dictionary<string, int> Calls { get; } = new(StringComparer.Ordinal);

        /// <inheritdoc />
        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args
        )
        {
            var method = targetMethod
                ?? throw new InvalidOperationException("The test proxy requires its real method.");

            Calls[method.Name] = Calls.GetValueOrDefault(method.Name) + 1;

            if (method.Name is "ShouldLogCommandCreate")
            {
                return Creation;
            }

            if (method.Name is "ShouldLogCommandExecute")
            {
                return Execution;
            }

            try
            {
                return method.Invoke(Inner, args);
            }
            catch (TargetInvocationException invocation) when (invocation.InnerException is { } original)
            {
                // WHY: Test reflection must not manufacture a wrapper around a real native/Host
                // exception while the production adapter's unchanged-object contract is being checked.
                GraphReadCleanup.Throw(original);

                throw;
            }
        }
    }

    /// <summary>Runs a real nested Host fault from command creation while execution callbacks are gated off.</summary>
    private sealed class CreationReenteringHostFault : DbCommandInterceptor
    {
        private bool _entered;
        internal DbContext? Other { get; set; }
        internal string Trigger { get; init; } = ReenteringHostFault.GraphInsert;
        internal Exception? Swallowed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (!_entered
                && result.CommandText == Trigger
                && Other is { } other)
            {
                _entered = true;

                try
                {
                    other.Database.ExecuteSqlRaw("SELECT `MissingEpochColumn` FROM `NativeGraphs`");
                }
                catch (Exception failure)
                {
                    Swallowed = failure;
                }
            }

            return result;
        }
    }

    /// <summary>Transfers one real native reader from a Host callback after an independently swallowed fault.</summary>
    private sealed class SuppressingHostReader : DbCommandInterceptor, IDisposable
    {
        internal const string Trigger = "SELECT 7 AS `OuterEpochReader`";
        private readonly string _mode;
        private DbCommand? _command;
        private bool _entered;

        public SuppressingHostReader(
            string mode
        )
        {
            _mode = mode;
        }

        internal DbContext? Other { get; set; }
        internal Exception? Swallowed { get; private set; }
        internal TransferredReader? Transferred { get; private set; }

        public void Dispose() => _command?.Dispose();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        ) => command.CommandText == Trigger && !_entered
            ? Transfer()
            : result;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText != Trigger || _entered)
            {
                return ValueTask.FromResult(result);
            }

            return _mode is "async-pending"
                ? TransferAsync(cancellationToken)
                : ValueTask.FromResult(Transfer());
        }

        private InterceptionResult<DbDataReader> Transfer()
        {
            _entered = true;
            var other = Other ?? throw new InvalidOperationException("The real transfer context is missing.");

            try
            {
                other.Database.ExecuteSqlRaw("SELECT `MissingEpochColumn` FROM `NativeGraphs`");
            }
            catch (Exception failure)
            {
                Swallowed = failure;
            }

            _command = other
                .Database
                .GetDbConnection()
                .CreateCommand();

            _command.Transaction = other.Database.CurrentTransaction!.GetDbTransaction();
            _command.CommandText = "SELECT 42";
            Transferred = new TransferredReader(_command.ExecuteReader());

            return InterceptionResult<DbDataReader>.SuppressWithResult(Transferred);
        }

        private async ValueTask<InterceptionResult<DbDataReader>> TransferAsync(
            CancellationToken cancellationToken
        )
        {
            _entered = true;
            await Task.Yield();
            var other = Other ?? throw new InvalidOperationException("The real transfer context is missing.");

            try
            {
                await other.Database.ExecuteSqlRawAsync(
                    "SELECT `MissingEpochColumn` FROM `NativeGraphs`",
                    cancellationToken);
            }
            catch (Exception failure)
            {
                Swallowed = failure;
            }

            _command = other
                .Database
                .GetDbConnection()
                .CreateCommand();

            _command.Transaction = other.Database.CurrentTransaction!.GetDbTransaction();
            _command.CommandText = "SELECT 42";
            Transferred = new TransferredReader(await _command.ExecuteReaderAsync(cancellationToken));

            return InterceptionResult<DbDataReader>.SuppressWithResult(Transferred);
        }
    }

    /// <summary>Disposes its genuine native reader before surfacing one known independent cleanup failure.</summary>
    private sealed class TransferredReader : ForwardingDbDataReader
    {
        public TransferredReader(
            DbDataReader inner
        )
            : base(inner) { }

        internal int DisposeAttempts { get; private set; }

        internal Exception CleanupFailure { get; } =
            new InvalidOperationException("Transferred reader cleanup failed.");

        public override object this[
            int ordinal
        ] => Inner[ordinal];

        public override object this[
            string name
        ] => Inner[name];

        public override int Depth => Inner.Depth;
        public override int FieldCount => Inner.FieldCount;
        public override bool HasRows => Inner.HasRows;
        public override bool IsClosed => Inner.IsClosed;
        public override int RecordsAffected => Inner.RecordsAffected;

        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner)
            .GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        public override T GetFieldValue<T>(
            int ordinal
        ) => Inner.GetFieldValue<T>(ordinal);

        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        public override bool NextResult() => Inner.NextResult();
        public override bool Read() => Inner.Read();

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => Inner.ReadAsync(cancellationToken);

        protected override void CloseReader() => Inner.Close();

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                DisposeAttempts++;
                Inner.Dispose();

                throw CleanupFailure;
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeAttempts++;
            await Inner.DisposeAsync();

            throw CleanupFailure;
        }

        // WHY: This fixture originally inherited DbDataReader.CloseAsync's synchronous
        // virtual Close dispatch; retaining that path preserves its callback/counter oracle.
        protected override Task CloseReaderAsync() => CloseReaderSynchronouslyAsync();
    }

    /// <summary>Supplies a genuine already-open native transaction only when testing real suppression.</summary>
    private sealed class HostBeginObserver : DbTransactionInterceptor
    {
        internal DbTransaction? Replacement { get; set; }
        internal int Starts { get; private set; }
        internal int Started { get; private set; }

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            Starts++;

            return ValueTask.FromResult(
                Replacement is { } native
                    ? InterceptionResult<DbTransaction>.SuppressWithResult(native)
                    : result);
        }

        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        )
        {
            Started++;

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Fails actual EF child cleanup once, leaving the Graph marker's later compensation available.</summary>
    private sealed class SavepointCleanupFaults : DbTransactionInterceptor
    {
        internal bool Armed { get; set; }
        internal bool RollbackObserved { get; private set; }
        internal bool ReleaseObserved { get; private set; }
        internal Exception RollbackFailure { get; } = new InvalidOperationException("EF child rollback failed.");
        internal Exception ReleaseFailure { get; } = new InvalidOperationException("EF child release failed.");

        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && !RollbackObserved)
            {
                RollbackObserved = true;

                throw RollbackFailure;
            }

            return result;
        }

        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(RollingBackToSavepoint(transaction, eventData, result));

        public override InterceptionResult ReleasingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && !ReleaseObserved)
            {
                ReleaseObserved = true;

                throw ReleaseFailure;
            }

            return result;
        }

        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(ReleasingSavepoint(transaction, eventData, result));
    }

    /// <summary>Uses the real EF pool's reset protocol with the selected proof model.</summary>
    public sealed class PoolEpochContext : DbContext
    {
        public PoolEpochContext(
            DbContextOptions<PoolEpochContext> options
        )
            : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Pauses an actual child rental-model read between validation and loan publication.</summary>
    public sealed class ModelReadBarrierContext : DbContext
    {
        public ModelReadBarrierContext(
            DbContextOptions<ModelReadBarrierContext> options
        )
            : base(options) { }

        internal Action? BeforeModelRead { get; set; }

        /// <inheritdoc />
        public override IModel Model
        {
            get
            {
                BeforeModelRead?.Invoke();

                return base.Model;
            }
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Awaits a compatible-context command fault before the outer Graph command dispatches.</summary>
    private sealed class ReenteringHostFault : DbCommandInterceptor
    {
        internal const string GraphInsert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)";
        private bool _entered;
        internal DbContext? Other { get; set; }
        internal Exception? Swallowed { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_entered
                && command.CommandText == GraphInsert
                && Other is { } other)
            {
                _entered = true;

                try
                {
                    await other.Database.ExecuteSqlRawAsync(
                        "SELECT `MissingEpochColumn` FROM `NativeGraphs`",
                        cancellationToken);
                }
                catch (Exception failure)
                {
                    Swallowed = failure;
                }
            }

            return result;
        }
    }
}
