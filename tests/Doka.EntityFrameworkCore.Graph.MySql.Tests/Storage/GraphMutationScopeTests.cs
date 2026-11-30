namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual native markers, host ownership and raw failure evidence without a graph writer.</summary>
public sealed class GraphMutationScopeTests
{
    private const string InsertOriginal = "INSERT INTO `MutationOriginal` (`Id`,`Value`) VALUES (2,20)";
    private const string InsertDerived = "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (2,20)";
    private readonly GraphDatabaseFixture _fixture;

    public GraphMutationScopeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> Interruptions
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_Completion_PreservesHostOwnershipAndKeepsBothGatesUntilOuterDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        context.Add(new NativeGraphInstance { Id = 99 });
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var thread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        using var observation = database.Probe.Observe();

        // Act
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreated);
        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        Assert.True(facts.HasQualifiedRollbackMarker);
        scope.Boundary.RecordPossibleEffect();
        var original = await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            InsertOriginal,
            null,
            cancellationToken);

        var derived = await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            InsertDerived,
            null,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);
        var overlap = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphSessionLease.OpenAsync(
                binding.Rental,
                execution,
                host,
                cancellationToken);
        });

        var releasedBeforeDispose = facts.GatesReleased;

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (var own = await ReadRelationAsync(context, cancellationToken);); automatic scope cleanup occurs
        // too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var own = await ReadRelationAsync(context, cancellationToken);
        await using var observer = database.CreateContext();
        var uncommitted = await ReadRelationAsync(observer, cancellationToken);
        await using (var fresh = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            host,
            cancellationToken))
        {
            fresh.ValidateNativeTransaction();
        }

        var retainedThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        await host.CommitAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (var committed = await
        // ReadRelationAsync(observer, cancellationToken);); this native identity transition is part of the assertion,
        // while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        var committed = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(1, original);
        Assert.Equal(1, derived);
        Assert.Same(facts, scope.Boundary);
        Assert.Same(binding, scope.Binding);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.EntryTransactionActive);
        Assert.True(facts.MarkerCreated);
        Assert.True(facts.MarkerReleased);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.False(releasedBeforeDispose);
        Assert.True(facts.GatesReleased);
        Assert.Null(facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(overlap)
                .Reason);

        Assert.Equal((11L, 2L, 2L), own);
        Assert.Equal((1L, 1L, 1L), uncommitted);
        Assert.Equal(own, committed);
        Assert.Equal(
            EntityState.Added,
            Assert.Single(context.ChangeTracker.Entries())
                .State);

        Assert.Equal(thread, retainedThread);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ANativeSecondCommandFault_RollsBackTheUnitAndPreservesTheHostSentinel(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        // Act
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (1,999)",
            null,
            cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);
        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        await host.CommitAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var committed = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.True(active);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(restored, committed);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task ExecuteAsync_Compensation_IgnoresTheExpiredForwardClockOrCanceledOperationToken(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
        var interruption = new AfterMutation(
            cancel
                ? operation.Cancel
                : clock.Expire);

        await using var context = database.CreateContext(interceptor: interruption);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) };
        var execution =
            new GraphExecutionScope(options, clock, observations: null, cancellationToken: operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            InsertOriginal,
            null,
            cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (var restored = await ReadRelationAsync(context, cancellationToken);); automatic scope cleanup
        // occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.True(interruption.Triggered);

        if (cancel)
        {
            Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(primary);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_AMissingMarker_PreservesActual1305CleanupAndDoesNotClaimLocalRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        await host.ReleaseSavepointAsync(scope.MarkerName, cancellationToken);
        var primary = new InvalidOperationException("The outer source failed after its marker was lost.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number),
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number));

        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Failed_ReleaseKeepsTheExactPrimaryAndCanStillRestoreTheKnownMarker(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults();
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        faults.FailRelease = true;

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.ReleaseFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.CompletionValidated);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary!));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_AFailedMarker_OpenPreservesItsPrimaryAndReleasesTheAcquiredNativeOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults { FailCreate = true };
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () =>
            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken));

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before await using (var fresh = await
        // MySqlGraphSessionLease.OpenAsync( and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using (var fresh = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            host,
            cancellationToken))
        {
            fresh.ValidateNativeTransaction();
        }

        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.CreateFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.LeaseAcquired);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_MissingHostTransaction_IsRejectedBeforeNativeAcquisitionOrMarkerCreation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        using var observation = database.Probe.Observe();

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                facts,
                cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(primary)
                .Reason);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.LeaseAcquired);
        Assert.Null(facts.EntryTransactionActive);
        Assert.Null(facts.FinalTransactionActive);
        Assert.False(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AnInactiveEntryTransaction_IsOnlyAnEntryFactNotProofOfAPriorHostAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("ROLLBACK", cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);
        });

        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(primary)
                .Reason);

        Assert.False(facts.EntryTransactionActive);
        Assert.False(facts.FinalTransactionActive);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal((1L, 1L, 1L), remaining);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ATransactionWithoutSavepoint_SupportRetainsTheTruthfulHostAbortRequirement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var builder = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            builder,
            false,
            true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Scoped<IRelationalTransactionFactory, NoSavepointFactory>()));

        await using var context = new NativeContext(builder.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(context);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        var primary = new InvalidOperationException("The native source failed without a local rollback marker.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.False(host.SupportsSavepoints);
        Assert.False(facts.SupportsSavepoints);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.True(facts.GatesReleased);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_Compensation_UsesTheCurrentCompatibleWrapperOfTheOriginalNativeTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(cancellationToken);
        await using var original = await context.Database.UseTransactionAsync(native, cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);

        // WHY: Ending original precedes the next host-wrapper/context/visibility action (await using var replacement
        // = await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition
        // is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await original!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var primary = new InvalidOperationException("The logical unit failed after a compatible wrapper change.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.NotSame(original, replacement);
        Assert.Same(native, replacement!.GetDbTransaction());
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.True(facts.GatesReleased);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ReplacingTheNativeTransaction_NeverCompensatesOrClosesTheNewHostUnit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var replacement =
        // await context.Database.BeginTransactionAsync(cancellationToken);); this native identity transition is part
        // of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await using var replacement = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var primary = new InvalidOperationException("The host replaced the native epoch.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var own = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var own = await ReadRelationAsync(context, cancellationToken);
        var activity = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.FinalIdentityVerified);
        Assert.Null(facts.FinalTransactionActive);
        Assert.Equal(4, facts.CleanupFailures.Count);
        Assert.Equal(
            4,
            facts
                .CleanupFailures
                .Distinct(ReferenceEqualityComparer.Instance)
                .Count());

        Assert.All(
            facts.CleanupFailures,
            error => Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(error)
                    .Reason));

        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.True(activity);
        Assert.Equal((11L, 1L, 1L), own);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AnActual_OpenCallbackDatabaseSwitchIsRejectedBeforeMarkerOrDependentDml(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        var route = new RouteAtOpen(other.Name);
        await using var context = database.CreateContext(interceptor: route);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        using var observation = database.Probe.Observe();

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                facts,
                cancellationToken);
        });

        var actual = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken);

        // Assert
        Assert.True(route.Changed);
        Assert.Equal(other.Name, actual);
        Assert.IsType<InvalidOperationException>(primary);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.CompletionValidated);
        Assert.False(facts.FinalIdentityVerified);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.DoesNotContain(database.Probe.Commands, command => command.Kind == "nonquery");
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Completion_RejectsATrackedDatabaseSwitchBeforeReleasingItsMarker(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        Assert.Equal(1L, previousTracking);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, true, cancellationToken);
            Assert.Equal(1L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Schema tracking makes raw USE visible to the pinned native connection before
            // Graph reaches its final database query; this setup must exercise that earlier guard.
            Assert.Equal(other.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
            await scope.CompensateAsync(primary!, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(primary)
                    .Reason);

            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.Null(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            Assert.Equal(4, recordedCleanup.Length);
            Assert.Equal(4, facts.CleanupFailures.Count);
            Assert.Same(recordedCleanup[0], facts.CleanupFailures[0]);
            Assert.Same(recordedCleanup[1], facts.CleanupFailures[1]);
            Assert.Same(recordedCleanup[2], facts.CleanupFailures[2]);
            Assert.Same(recordedCleanup[3], facts.CleanupFailures[3]);
            Assert.All(
                facts.CleanupFailures,
                error =>
                {
                    Assert.Equal(
                        GraphQueryFailureReason.SessionChanged,
                        Assert.IsType<GraphQueryException>(error)
                            .Reason);

                    Assert.NotSame(primary, error);
                });

            Assert.NotSame(recordedCleanup[0], recordedCleanup[1]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[2], recordedCleanup[3]);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 2L, 2L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_Compensation_KeepsItsPrimaryWhenATrackedDatabaseSwitchBlocksAllThreeGuards(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        Assert.Equal(1L, previousTracking);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, true, cancellationToken);
            Assert.Equal(1L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            var primary = new InvalidOperationException("The source failed before its final route changed.");
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Schema tracking makes raw USE visible to the pinned native connection before
            // Graph reaches its final database query; this setup must exercise that earlier guard.
            Assert.Equal(other.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            await scope.CompensateAsync(primary, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.Null(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            Assert.Equal(4, recordedCleanup.Length);
            Assert.Equal(4, facts.CleanupFailures.Count);
            Assert.Same(recordedCleanup[0], facts.CleanupFailures[0]);
            Assert.Same(recordedCleanup[1], facts.CleanupFailures[1]);
            Assert.Same(recordedCleanup[2], facts.CleanupFailures[2]);
            Assert.Same(recordedCleanup[3], facts.CleanupFailures[3]);
            Assert.All(
                facts.CleanupFailures,
                error =>
                {
                    Assert.Equal(
                        GraphQueryFailureReason.SessionChanged,
                        Assert.IsType<GraphQueryException>(error)
                            .Reason);

                    Assert.NotSame(primary, error);
                });

            Assert.NotSame(recordedCleanup[0], recordedCleanup[1]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[2], recordedCleanup[3]);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 2L, 2L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Completion_RejectsAnUntrackedDatabaseSwitchAfterItsMarkerWasReleased(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, false, cancellationToken);
            Assert.Equal(0L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Disabling this session notification keeps the real client/server routes different.
            // Prove that prerequisite before Graph runs so this case cannot silently test the early guard.
            Assert.Equal(database.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
            await scope.CompensateAsync(primary!, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.IsType<InvalidOperationException>(primary);
            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.True(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.True(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            var cleanup = Assert.IsType<InvalidOperationException>(Assert.Single(facts.CleanupFailures));
            Assert.Same(Assert.Single(recordedCleanup), cleanup);
            Assert.NotSame(primary, cleanup);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 2L, 2L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        CompensateAsync_Compensation_KeepsItsPrimaryWhenUntrackedFinalDatabaseIdentityFailsAfterLocalRollback(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, false, cancellationToken);
            Assert.Equal(0L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            var primary = new InvalidOperationException("The source failed before its final route changed.");
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Disabling this session notification keeps the real client/server routes different.
            // Prove that prerequisite before Graph runs so this case cannot silently test the early guard.
            Assert.Equal(database.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            await scope.CompensateAsync(primary, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.True(facts.MarkerReleased);
            Assert.True(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.True(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            var cleanup = Assert.IsType<InvalidOperationException>(Assert.Single(facts.CleanupFailures));
            Assert.Same(Assert.Single(recordedCleanup), cleanup);
            Assert.NotSame(primary, cleanup);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 1L, 1L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task CompleteAsync_InterruptionAfterSuccessfulMarker_ReleaseLeavesEffectsForAnExplicitHostAbort(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
        var interruption = new AfterMarkerRelease(
            cancel
                ? operation.Cancel
                : clock.Expire);

        await using var context = database.CreateContext(interceptor: interruption);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) },
            clock,
            observations: null,
            cancellationToken: operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
        // database.CreateContext();); this native identity transition is part of the assertion, while using remains
        // exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.True(interruption.Triggered);

        if (cancel)
        {
            var canceled = Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
            Assert.Equal(operation.Token, canceled.CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(primary);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerCreated);
        Assert.True(facts.MarkerReleased);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.CompletionValidated);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 2L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_IndependentCleanupFailures_KeepTheirOriginalObjectsAndOrderAfterThePrimary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults();
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (1,999)",
            null,
            cancellationToken));

        faults.FailRollback = true;
        faults.FailRelease = true;

        // Act
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Same(faults.RollbackFailure, error),
            error => Assert.Same(faults.ReleaseFailure, error));

        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ACanceledCleanupToken_CannotBeMistakenForSuccessfulLocalRestoration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        using var cleanup = new CancellationTokenSource();
        await cleanup.CancelAsync();
        var primary = new InvalidOperationException("The unit failed before its cleanup was canceled.");

        // Act
        await scope.CompensateAsync(primary, cleanup.Token);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.Null(facts.FinalTransactionActive);
        Assert.False(facts.FinalIdentityVerified);
        Assert.Equal(3, facts.CleanupFailures.Count);
        Assert.All(facts.CleanupFailures, error => Assert.IsType<OperationCanceledException>(error, exactMatch: false));
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal((11L, 2L, 1L), remaining);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_DisposingAnUnfinishedUnit_RestoresItsMarkerWithoutCommittingTheHost(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);

        // Act
        await scope.DisposeAsync();
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);
        var rejected = Record.Exception(() => scope.Validate(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(facts.PrimaryFailure);
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ANativeSnapshot1020Abort_IsDistinctFromTheSubsequentMissingMarkerCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        if (database.Target.IsMariaDb)
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION innodb_snapshot_isolation = ON", cancellationToken);
        }
        else
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        var before = await ScalarAsync(
            context,
            "SELECT `Value` FROM `MutationOriginal` WHERE `Id`=1",
            cancellationToken);

        await using var writer = database.CreateContext();
        var affected = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `MutationOriginal` SET `Value`=2 WHERE `Id`=1",
            cancellationToken);

        // Act
        var primary = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () =>
            {
                await using var reader = await MySqlGraphCommand.ReadAsync(
                    scope.Lease,
                    execution,
                    "SELECT `Id`,`Value` FROM `MutationOriginal` WHERE `Id`=1 FOR UPDATE",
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
                        scope.Lease,
                        execution,
                        sql,
                        null,
                        callbackCancellationToken);
                },
                cancellationToken);

        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before await using var observer = database.CreateContext();
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var observer = database.CreateContext();
        var committed = await ReadRelationAsync(observer, cancellationToken);
        var finalValue = await ScalarAsync(
            observer,
            "SELECT `Value` FROM `MutationOriginal` WHERE `Id`=1",
            cancellationToken);

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(1, affected);
        var abort = Assert.IsType<MySqlException>(primary);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            abort.Number);

        Assert.Equal(
            database.Target.IsMariaDb
                ? "HY000"
                : "40001",
            abort.SqlState);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.EntryTransactionActive);
        Assert.False(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.False(facts.MarkerRolledBack);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number),
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number));

        Assert.Equal((1L, 1L, 1L), committed);
        Assert.Equal(2, finalValue);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_AnAmbiguousPost_ReleaseFaultDoesNotCertifyAMissingRollbackMarker(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults();
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        faults.FailAfterRelease = true;

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.ReleaseFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.CompletionValidated);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number),
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number));

        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary!));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_APendingRealMarker_ReleaseCannotBeDisposedOrUnlockAnotherOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var barrier = new MarkerBarrier();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        using var overlapCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? schedule = null;
        Task<Exception?>? disposal = null;
        Task<Exception?>? overlapProbe = null;
        var rejectedImmediately = false;
        var overlapRejectedImmediately = false;
        var earlyGateRelease = false;

        // Act
        var completing = scope
            .CompleteAsync(cancellationToken)
            .AsTask();

        try
        {
            var reached = await Task
                .WhenAny(completing, barrier.Reached)
                .WaitAsync(cancellationToken);

            if (!ReferenceEquals(reached, barrier.Reached))
            {
                await completing;
                throw new InvalidOperationException("The native marker release did not reach its callback.");
            }

            disposal = Record

                // WHY: The barrier is released and all probe tasks are drained before the scope, host and token source
                // dispose.
                // WHY: Scope is explicitly released at the selected test transition and again on the final
                // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using
                // owner.
                // ReSharper disable once AccessToDisposedClosure
                // ReSharper disable once DisposeOnUsingVariable
                .ExceptionAsync(async () => await scope.DisposeAsync())
                .AsTask();

            rejectedImmediately = disposal.IsCompleted;
            earlyGateRelease = facts.GatesReleased;
            overlapProbe = Record
                .ExceptionAsync(async () =>
                {
                    await using var unexpected = await MySqlGraphSessionLease.OpenAsync(
                        binding.Rental,
                        execution,

                        // WHY: The barrier is released and all probe tasks are drained before the scope, host and token
                        // source dispose.
                        // ReSharper disable once AccessToDisposedClosure
                        host,

                        // WHY: The barrier is released and all probe tasks are drained before the scope, host and token
                        // source dispose.
                        // ReSharper disable once AccessToDisposedClosure
                        overlapCancellation.Token);
                })
                .AsTask();

            overlapRejectedImmediately = overlapProbe.IsCompleted;
        }
        catch (Exception failure)
        {
            schedule = failure;
        }
        finally
        {
            // WHY: Release before joining either owner even if the contract regresses, preventing self-dependency.
            barrier.Release();
        }

        var completionError = await Record.ExceptionAsync(() => completing);
        var disposalError = disposal is null
            ? null
            : await disposal;

        // WHY: This explicit scope.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var finalDisposalError = await Record.ExceptionAsync(async () => await scope.DisposeAsync());

        if (overlapProbe is { IsCompleted: false })
        {
            // WHY: Even a regressed queue that has not resumed after gate release must drain.
            // The lease factory compensates cancellation before publishing an acquired owner.
            await overlapCancellation.CancelAsync();
        }

        // WHY: A regressed queuing probe can acquire only after the original gates are released.
        // Its own await-using still disposes that unexpected owner before this test asserts failure.
        var overlap = overlapProbe is null
            ? null
            : await overlapProbe;

        var own = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Null(schedule);
        Assert.True(rejectedImmediately);
        Assert.IsType<InvalidOperationException>(disposalError);
        Assert.Null(completionError);
        Assert.Null(finalDisposalError);
        Assert.False(earlyGateRelease);
        Assert.True(overlapRejectedImmediately);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(overlap)
                .Reason);

        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 1L), own);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task CompleteAsync_AFailedCompletionCheckpoint_RetainsItsPrimaryForFallbackCompensation(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) },
            clock,
            observations: null,
            cancellationToken: operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);

        if (cancel)
        {
            await operation.CancelAsync();
        }
        else
        {
            clock.Expire();
        }

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(primary)));
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.False(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task OpenAsync_MutationLeaseAcquisition_PreservesRealCancellationEvenWhenIndependentCloseFails(
        string target,
        bool cleanupFailure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var faults = new OpenCancellationFaults(operation, cleanupFailure);
        await using var context = database.CreateContext(interceptor: faults);
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), operation.Token);
        var facts = new MySqlGraphMutationBoundary();

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            // WHY: A transaction-free lease reaches real physical close compensation. A required
            // Host transaction retains another EF reference and therefore suppresses that physical close.
            await using var unexpected = await MySqlGraphSessionLease.OpenAsync(
                rental,
                execution,
                null,
                facts,
                cancellationToken);
        });

        facts.RecordPrimary(primary!);
        var afterFailure = context.Database.GetDbConnection()
            .State;

        await using (var fresh = await MySqlGraphSessionLease.OpenAsync(
            rental,
            new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
            null,
            cancellationToken))
        {
            fresh.ValidateNativeTransaction();
        }

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
        Assert.Equal(operation.Token, canceled.CancellationToken);
        Assert.Same(canceled, facts.PrimaryFailure);
        Assert.True(faults.CanceledAfterOpen);

        if (cleanupFailure)
        {
            Assert.Same(faults.CloseFailure, Assert.Single(facts.CleanupFailures));
            Assert.Equal(ConnectionState.Open, afterFailure);
        }
        else
        {
            Assert.Empty(facts.CleanupFailures);
            Assert.Equal(ConnectionState.Closed, afterFailure);
        }

        Assert.Equal(2, faults.CloseAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Null(GraphFailures.Inspect(canceled));
    }

    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var setup = database.CreateContext();
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationSentinel` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationOriginal` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationDerived` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationSentinel` VALUES (1,1)", cancellationToken);
            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationOriginal` VALUES (1,1)", cancellationToken);
            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationDerived` VALUES (1,1)", cancellationToken);

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static Task<int> HostBeforeAsync(
        NativeContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        "UPDATE `MutationSentinel` SET `Value`=11 WHERE `Id`=1",
        cancellationToken);

    /// <summary>Changes only this host session's database using its provider's identifier delimiter.</summary>
    private static Task<int> UseDatabaseAsync(
        NativeContext context,
        string database,
        CancellationToken cancellationToken
    )
    {
        // WHY: A database identifier cannot be passed as a SQL value parameter; use the native delimiter.
        var sql = $$"""
            USE {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(database)
            }}
            """;

        return context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }

    /// <summary>Controls only this native session's schema notifications, without changing its database.</summary>
    private static Task<int> SetSchemaTrackingAsync(
        NativeContext context,
        bool enabled,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        enabled
            ? "SET SESSION session_track_schema = ON"
            : "SET SESSION session_track_schema = OFF",
        cancellationToken);

    /// <summary>
    /// Restores the borrowed native session's route and setting before releasing its extra EF reference.
    /// </summary>
    private static async Task RestoreSchemaTrackingRouteAsync(
        NativeContext context,
        string database,
        long previousTracking
    )
    {
        // WHY: The extra reference retains this exact native session even after the Host abort.
        // Restoration must outlive operation cancellation and attempt each independently owned cleanup.
        Exception? failure = null;

        try
        {
            await UseDatabaseAsync(context, database, CancellationToken.None);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await SetSchemaTrackingAsync(context, previousTracking != 0, CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        // WHY: Fresh observer contexts own no open reference. Balance this helper's reference even
        // when the host already owns an open transaction; the raw scalar helper does not open EF.
        await context.Database.OpenConnectionAsync(cancellationToken);
        Exception? failure = null;
        object? result = null;

        try
        {
            result = await GraphTemporaryWorksetTests.ScalarAsync(context, sql, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);

        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task<(long Sentinel, long Originals, long Derived)> ReadRelationAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var sentinel = await ScalarAsync(
            context,
            "SELECT `Value` FROM `MutationSentinel` WHERE `Id`=1",
            cancellationToken);

        var originals = await ScalarAsync(context, "SELECT COUNT(*) FROM `MutationOriginal`", cancellationToken);
        var derived = await ScalarAsync(context, "SELECT COUNT(*) FROM `MutationDerived`", cancellationToken);

        return (sentinel, originals, derived);
    }

    /// <summary>Advances only after actual INSERT completion, without a wall-clock speed assertion.</summary>
    private sealed class MutationClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        internal void Expire() => _now = 1;
    }

    /// <summary>Interrupts the operation after a real DML effect and before its forward post-check.</summary>
    private sealed class AfterMutation : DbCommandInterceptor
    {
        private readonly Action _interrupt;

        public AfterMutation(
            Action interrupt
        )
        {
            _interrupt = interrupt;
        }

        internal bool Triggered { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText == InsertOriginal)
            {
                Triggered = true;
                _interrupt();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Interrupts only after native release succeeds, while returning successful callback completion.
    /// </summary>
    private sealed class AfterMarkerRelease : DbTransactionInterceptor
    {
        private readonly Action _interrupt;

        public AfterMarkerRelease(
            Action interrupt
        )
        {
            _interrupt = interrupt;
        }

        internal bool Triggered { get; private set; }

        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered)
            {
                Triggered = true;
                _interrupt();
            }

            // WHY: The forward checkpoint must observe interruption after ReleaseSavepointAsync
            // returns normally and the scope records MarkerReleased; throwing here would be ambiguous release.
            return Task.CompletedTask;
        }
    }

    /// <summary>Fails real EF markers while leaving the native host and subsequent cleanup available.</summary>
    private sealed class MarkerFaults : DbTransactionInterceptor
    {
        internal bool FailCreate { get; set; }
        internal bool FailRollback { get; set; }
        internal bool FailRelease { get; set; }
        internal bool FailAfterRelease { get; set; }
        internal Exception CreateFailure { get; } = new InvalidOperationException("Native marker creation failed.");
        internal Exception RollbackFailure { get; } = new InvalidOperationException("Native marker rollback failed.");
        internal Exception ReleaseFailure { get; } = new InvalidOperationException("Native marker release failed.");

        public override ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailCreate)
            {
                FailCreate = false;
                throw CreateFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailRollback)
            {
                FailRollback = false;
                throw RollbackFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailRelease)
            {
                FailRelease = false;
                throw ReleaseFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailAfterRelease)
            {
                FailAfterRelease = false;
                throw ReleaseFailure;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Holds an actual EF release callback until the test has inspected pending ownership.</summary>
    private sealed class MarkerBarrier : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);

            return result;
        }
    }

    /// <summary>Fails only after a real open and then independently at that open's real close compensation.</summary>
    private sealed class OpenCancellationFaults : DbConnectionInterceptor
    {
        private readonly CancellationTokenSource _operation;

        private bool _failClose;

        public OpenCancellationFaults(
            CancellationTokenSource operation,
            bool failClose
        )
        {
            _operation = operation;
            _failClose = failClose;
            CloseFailure = new InvalidOperationException("Acquisition close failed.");
        }

        internal bool CanceledAfterOpen { get; private set; }
        internal int CloseAttempts { get; private set; }
        internal Exception CloseFailure { get; }

        public override Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!CanceledAfterOpen)
            {
                CanceledAfterOpen = true;
                _operation.Cancel();
            }

            return Task.CompletedTask;
        }

        public override ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_failClose)
            {
                _failClose = false;
                throw CloseFailure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Changes the actual session database from the host's real connection-open callback.</summary>
    private sealed class RouteAtOpen : DbConnectionInterceptor
    {
        private readonly string _database;

        public RouteAtOpen(
            string database
        )
        {
            _database = database;
        }

        internal bool Changed { get; private set; }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Changed)
            {
                return;
            }

            await using var command = connection.CreateCommand();

            // WHY: The fixture owns this generated identifier; production code never interpolates a host address.
            command.CommandText = $$"""USE `{{_database}}`""";
            await command.ExecuteNonQueryAsync(cancellationToken);
            Changed = true;
        }
    }

    /// <summary>Exercises EF's actual unsupported-savepoint contract over a real native transaction.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NoSavepointFactory : RelationalTransactionFactory
    {
        public NoSavepointFactory(
            RelationalTransactionFactoryDependencies dependencies
        )
            : base(dependencies) { }

        /// <inheritdoc />
        public override RelationalTransaction Create(
            IRelationalConnection connection,
            DbTransaction transaction,
            Guid transactionId,
            IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger,
            bool transactionOwned
        ) => new NoSavepointTransaction(
            connection,
            transaction,
            transactionId,
            logger,
            transactionOwned,
            Dependencies.SqlGenerationHelper);
    }

    /// <summary>Preserves real native transaction/ownership behavior while declaring no local-marker support.</summary>
    private sealed class NoSavepointTransaction : RelationalTransaction
    {
        public NoSavepointTransaction(
            IRelationalConnection connection,
            DbTransaction transaction,
            Guid transactionId,
            IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger,
            bool transactionOwned,
            ISqlGenerationHelper sql
        )
            : base(connection, transaction, transactionId, logger, transactionOwned, sql) { }

        public override bool SupportsSavepoints => false;
    }
}
