namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
