namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnIndependentlyChangingRule_RequiresItsRealHostProofBeforeSourceOrEffectIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken, nested: true);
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

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        // WHY: Snapshot before compensation adds marker/session cleanup commands. The only
        // admitted call-time command is the actual session-state probe, which reads no Host source.
        var commandsBeforeCompensation = database.Probe.Commands;
        var healthSql = GraphNativeTransactionOracle.HealthSql(frame.Lease);

        var sourceOrEffectCommands = commandsBeforeCompensation
            .Where(command => command.Sql != healthSql)
            .ToArray();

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

        Assert.NotEmpty(commandsBeforeCompensation);
        Assert.Empty(sourceOrEffectCommands);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Protect_JoinedEndpoints_UseTheCompleteProtectedConvertedPrincipalTuple(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken, joined: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var source = operation.Binding.Descriptor.Sources.First(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var tuple = source.SourceKey!
            .DependentForeignKey
            .Select(property => property.Name)
            .ToArray();

        var nativeTuple = source
            .SourceKey
            .PrincipalKey
            .Select(property => protection.From!.Value(property.Metadata))
            .ToArray();

        var originalCommands = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("GuardOriginal", StringComparison.Ordinal))
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey.BindingKind);
        Assert.Equal(s_expectedStringGraphTenantFromStorageId, tuple);
        Assert.Equal([7L, 1L, s_firstNode], nativeTuple);
        Assert.Contains(
            originalCommands,
            command => command.Sql.Contains("FromStorageId", StringComparison.Ordinal)
                && command.Sql.Contains("ToStorageId", StringComparison.Ordinal));

        Assert.Contains(
            originalCommands.SelectMany(command => command.Parameters),
            parameter => Equals(parameter.Value, s_firstNode.ToString("D", CultureInfo.InvariantCulture)));

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_LocalRollback_KeepsNativeAbsenceLocksAndTheHostSentinelUntilExplicitAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `GuardScopes` SET `Sentinel` = 11 WHERE `Graph` = 7",
            cancellationToken);

        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var metadata = host.Model.FindEntityType(typeof(GuardOriginalA))!;
        var idMapping = metadata.FindProperty(nameof(GuardOriginalA.StorageId))!.GetRelationalTypeMapping();
        var textMapping = metadata.FindProperty(nameof(GuardOriginalA.Name))!.GetRelationalTypeMapping();
        var primary = new InvalidOperationException("The consumer failed after its real original INSERT.");
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        var rolledBackCount = -1L;
        var beforeAbortSentinel = -1L;
        var reconciliation = MySqlGraphProtectionRollback.Unverified;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            protection.BeforeEffect();
            await MySqlGraphCommand.ExecuteAsync(
                frame.Lease,
                execution,
                """
                INSERT INTO `GuardOriginalA` (`Graph`,`Tenant`,`StorageId`,`Name`,`From`,`To`,`Enabled`,
                `Deleted`,`Payload`) VALUES (7,1,@id,'attempt',@from,@to,1,0,'graph-attempt')
                """,
                [
                    new MySqlGraphParameter("id", idMapping, s_originalId, false),
                    new MySqlGraphParameter("from", textMapping, FirstName, false),
                    new MySqlGraphParameter("to", textMapping, SecondName, false),
                ],
                cancellationToken);

            await frame.CompensateAsync(primary, cancellationToken);
            reconciliation = protection.ReconcileRollback();

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            rolledBackCount = await CountAsync(host, "GuardOriginalA", cancellationToken);
            beforeAbortSentinel = await ScalarAsync(
                host,
                "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
                cancellationToken);

            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalA),
                s_originalId,
                FirstName,
                SecondName,
                "after-abort",
                enabled: true,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                audit,
                pending,
                ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread,
                ((MySqlConnection)host.Database.GetDbConnection()).ServerThread,
                watchdog.Token);

            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var remaining = await CountAsync(observer, "GuardOriginalA", cancellationToken);
        var finalSentinel = await ScalarAsync(
            observer,
            "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
            cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphProtectionRollback.NativeLocksRetained, reconciliation);
        Assert.Equal(0L, rolledBackCount);
        Assert.Equal(11L, beforeAbortSentinel);
        Assert.Equal(1L, finalSentinel);
        Assert.Equal(1L, remaining);
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnEstablishedOldReadView_DoesNotReplaceTheProtectedCurrentOwner(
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
                    From = FirstName,
                    To = SecondName,
                    Enabled = false,
                    Payload = "old",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var old = await host
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .Select(row => row.Name)
            .ToArrayAsync(cancellationToken);

        await using (var writer = database.CreateContext())
        {
            await writer
                .Set<GuardOriginalB>()
                .Where(row => row.Graph == 7 && row.StorageId == s_originalId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Enabled, true)
                        .SetProperty(row => row.Payload, "current"),
                    cancellationToken);
        }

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
        var owner = protection.Originals.Single();
        var currentPayload = owner.Value(owner.Source.Metadata.FindProperty(nameof(GuardOriginalB.Payload))!);
        var stillOld = await host
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .Select(row => row.Name)
            .ToArrayAsync(cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Empty(old);
        Assert.Empty(stillOld);
        Assert.Equal("current", currentPayload);
        Assert.Equal(typeof(GuardOriginalB), owner.Source.Metadata.ClrType);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }
}
