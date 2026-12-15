namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnUninitializedLayout_CannotBePromotedToCoverageByALocalGuard(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "native",
            named: false,
            cancellationToken,
            initialize: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.Scope,
            cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0L, headers);
        Assert.True(facts.MarkerRolledBack);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Protect_PhysicalScopeIsolation_AllowsADistinctScopeToInsertWhileTheHostIsOpen(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        int affected;
        bool holderStillActive;
        var commandStart = database.Probe.Commands.Count;

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalB),
                s_originalId,
                FirstName,
                SecondName,
                "other-scope",
                enabled: true,
                watchdog.Token,
                graph: 8);

            // WHY: A native lock oracle distinguishes a cross-scope protection conflict from
            // an unexplained watchdog expiry without relaxing the required foreign progress.
            while (!pending.IsCompleted)
            {
                var blocked = await WriterReadBasisFixture.ReadLockWaitAsync(audit, waiter, holder, watchdog.Token);

                if (blocked is not null)
                {
                    throw CrossScopeBlockFailure(blocked, database.Probe.Commands, commandStart);
                }
            }

            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
            holderStillActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
            // disposition and independent native rows.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            var failure = primary;

            try
            {
                await frame.CompensateAsync(primary, CancellationToken.None);

                // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
                // disposition and independent native rows.
                // ReSharper disable once DisposeOnUsingVariable
                await frame.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            var completedFailure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
            GraphReadCleanup.Throw(completedFailure);

            throw;
        }

        // Assert
        Assert.Equal(1, affected);
        Assert.True(holderStillActive);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_ANamedOwner_IsResolvedAcrossAllCurrentPhysicalSourcesWithNativeAliasEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = SecondName,
                    To = FirstName,
                    Enabled = true,
                    Payload = "actual-owner",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: true, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var original = protection.Originals.Single();
        var source = original.Source.Metadata.ClrType;
        var locator = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.StorageId))!);
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.To))!);
        var storedName = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Name))!);
        var physicalOrder = original.Source.Metadata.FindPrimaryKey()!
            .Properties
            .Select(property => property.Name)
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalB), source);
        Assert.Equal(s_originalId, locator);
        Assert.Equal(SecondName, storedFrom);
        Assert.Equal(FirstName, storedTo);
        Assert.Equal("e" + (char)0x0301 + "dge ", storedName);
        Assert.Equal(s_expectedStringGraphTenantStorageId, physicalOrder);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_TwoPhysicalSources_CannotPartitionOneNativeLogicalOwnerByTheirSourceSlots(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "EDGE",
                    From = FirstName,
                    To = SecondName,
                    Enabled = true,
                });

            seed.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = SecondName,
                    To = FirstName,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: true, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_ReadCommittedRecordLocks_AreNotReportedAsAbsenceProtection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            IsolationLevel.ReadCommitted,
            transaction.GetDbTransaction()
                .IsolationLevel);

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
    }

    private static InvalidOperationException CrossScopeBlockFailure(
        WriterLockWaitObservation blocked,
        IReadOnlyList<NativeCommandObservation> commands,
        int commandStart
    )
    {
        var reads = commands
            .Skip(commandStart)
            .Where(command => command.Kind == "reader"
                && command.Sql.Contains("`GuardOriginalB`", StringComparison.Ordinal)
                && (command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                    || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal)))
            .ToArray();

        return new InvalidOperationException(
            "Distinct-scope insertion was blocked by the Host: "
            + JsonSerializer.Serialize(
                new
                {
                    Wait = blocked,
                    Reads = reads,
                }));
    }
}
