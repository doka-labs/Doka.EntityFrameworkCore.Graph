namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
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
        var duplicate = await Record.ExceptionAsync(async ()
            => await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken));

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        var preparer = GraphHostProofServiceRegistration.Original<ICommandBatchPreparer>(services);

        var executor = GraphHostProofServiceRegistration.Original<IBatchExecutor>(services);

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
        var error = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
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
        var duplicate = await Record.ExceptionAsync(async ()
            => await MySqlGraphCommand.ExecuteAsync(frame.Lease, execution, insert, null, cancellationToken));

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
}
