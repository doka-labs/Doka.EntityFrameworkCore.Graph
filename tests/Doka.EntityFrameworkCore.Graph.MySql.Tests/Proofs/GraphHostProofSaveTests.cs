namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the real explicit Host save before the first typed graph access.</summary>
public sealed class GraphHostProofSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected Testcontainers servers.</param>
    public GraphHostProofSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs each Host component composition on every selected native server.</summary>
    public static TheoryData<string, bool> Compositions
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

    /// <summary>Runs the same native behavior on every selected patch profile.</summary>
    public static TheoryData<string> Targets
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

    /// <summary>Preserves the original Task and token when no selected write exists.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task SaveGraphHostChangesAsync_An_EmptySelectedPlanReturnsTheExactHostTask(
        string target,
        bool canceled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var suppliedCancellationToken = canceled
            ? new CancellationToken(canceled: true)
            : cancellationToken;

        var hostTask = canceled
            ? Task.FromCanceled<int>(suppliedCancellationToken)
            : Task.FromResult(17);

        var observedCancellationToken = CancellationToken.None;
        var calls = 0;

        // Act
        var returned = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                observedCancellationToken = callbackCancellationToken;
                calls++;

                return hostTask;
            },
            suppliedCancellationToken);

        // Assert
        Assert.Same(hostTask, returned);
        Assert.Equal(suppliedCancellationToken, observedCancellationToken);
        Assert.Equal(1, calls);
        Assert.Null(context.Database.CurrentTransaction);
    }

    /// <summary>Leaves ordinary unrelated EF persistence and its automatic transaction with the Host.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AnUnrelatedHost_SaveKeepsNativeEfAutomaticTransactionBehavior(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        context.Add(new GraphHostSaveTestModel.Sentinel { Id = 9 });

        // Act
        var result = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var rows = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveSentinels` WHERE `Id` = 9",
            cancellationToken);

        // Assert
        Assert.Equal(1, result);
        Assert.Equal(1, rows);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Persists eligibility withdrawal with opaque proof values before Graph is called.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task SaveGraphHostChangesAsync_FirstRule_SaveChangesActualEligibilityAndTheHostOwnedProof(
        string target,
        bool combined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(
            _fixture,
            target,
            combined,
            cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var calls = 0;

        // Act
        var result = await context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                return context.SaveChangesAsync(callbackCancellationToken);
            },
            cancellationToken);

        var participates = await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .ContainsNodeAsync(11L, cancellationToken);

        var persisted = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Id` = 7 AND `Revision` = 'state-1002'",
            cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(2, result);
        Assert.Equal(1, calls);
        Assert.False(participates);
        Assert.Equal(1, persisted);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a relevant save before invoking the Host when no native Host transaction exists.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_Relevant_SaveWithoutAHostTransactionDoesNotCallTheDelegate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                return context.SaveChangesAsync(callbackCancellationToken);
            },
            cancellationToken));

        var original = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, calls);
        Assert.Equal(1, original);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not treat a successful delegate return as persisted selected effects.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_ASuppressedHost_SaveCannotPublishVerifiedProgress(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            _ => Task.FromResult(99),
            cancellationToken));

        var remaining = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7",
            cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(1, remaining);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rolls back real source effects when their mapped Host proof was not advanced.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_MissingRequiredHostAdvancement_RollsBackTheActualSourceChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(rule);

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken));

        var remaining = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7",
            cancellationToken);

        var owner = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(1, remaining);
        Assert.Equal(1, owner);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Keeps the exact callback failure after native rollback and leaves earlier Host work intact.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_CallbackFailure_PreservesPrimaryIdentityAndThePrecedingHostPrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `HostSaveSentinels` (`Id`) VALUES (9)",
            cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var localCancellationToken = new CancellationToken(canceled: true);
        var primary =
            new OperationCanceledException("The Host callback failed after its actual save.", localCancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async signalCancellationToken =>
            {
                await context.SaveChangesAsync(signalCancellationToken);

                throw primary;
            },
            cancellationToken));

        var prefix = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveSentinels` WHERE `Id` = 9",
            cancellationToken);

        var restored = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7",
            cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(primary, failure);
        Assert.Equal(localCancellationToken, primary.CancellationToken);
        Assert.Equal(1, prefix);
        Assert.Equal(1, restored);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(primary)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Verifies known selected effects from frozen inputs after AcceptAllChanges.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_ALaterTracker_ChangeCannotReplaceTheActualPersistedKnownValue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        // Act
        var result = await context.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                var saved = await context.SaveChangesAsync(callbackCancellationToken);
                owner.Revision = "later-tracker-value";

                return saved;
            },
            cancellationToken);

        var persisted = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1002'",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(2, result);
        Assert.Equal(1, persisted);
        Assert.Equal("later-tracker-value", owner.Revision);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a successful native save whose Host interceptor changed its admitted parameter.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AChangedNativeParameter_CannotPublishTheAttemptedHostStamp(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        var mutation = new HostVersionParameterMutation();
        await using var context = database.CreateContext(tenant: 7, interceptor: mutation);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        mutation.Armed = true;
        var calls = 0;
        var saved = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                calls++;
                saved = await context.SaveChangesAsync(callbackCancellationToken);

                return saved;
            },
            cancellationToken));

        var restoredOwner = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            cancellationToken);

        var restoredRule = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(1, mutation.Mutations);
        Assert.Equal(1, calls);
        Assert.Equal(2, saved);
        Assert.Equal(1, restoredOwner);
        Assert.Equal(1, restoredRule);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Proves a whole native abort through the actual admitted EF child and its command stage.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_ANativeStaleAuxiliary_UpdateInsideTheRealCChildProvesHostAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        var observed = new AuxiliaryFailureObservation();
        await using var context = GraphHostSaveTestModel.CreateSingleBatchContext(database, observed);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `HostSaveSentinels` (`Id`,`Value`) VALUES (9,0)",
            cancellationToken);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, true, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `HostSaveSentinels` (`Id`,`Value`) VALUES (10,0)",
            cancellationToken);

        var stale = await context
            .Set<GraphHostSaveTestModel.Sentinel>()
            .SingleAsync(
                row => row.Id == 9,
                cancellationToken);

        await using (var writer = database.CreateContext(tenant: 7))
        {
            await writer.Database.ExecuteSqlRawAsync(
                "UPDATE `HostSaveSentinels` SET `Value` = 1 WHERE `Id` = 9",
                cancellationToken);
        }

        context.Remove(rule);
        stale.Value = 2;
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        await using var contender = database.CreateContext(tenant: 7);

        // Act
        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
                context.SaveChangesAsync,
                cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                contender,
                "SELECT `Id` FROM `HostSaveSentinels` WHERE `Id`=9 FOR UPDATE",
                async callbackCancellationToken =>
                    _ = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, callbackCancellationToken),
                cancellationToken);

        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        var prefix = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveSentinels` WHERE `Id` = 10",
            cancellationToken);

        var other = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT `Value` FROM `HostSaveSentinels` WHERE `Id` = 9",
            cancellationToken);

        var originalOwner = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            Assert.IsType<MySqlException>(failure?.GetBaseException())
                .Number);

        Assert.Same(failure.GetBaseException(), observed.NativeFailure);
        Assert.Equal(
            GraphRollbackDisposition.HostAlreadyRolledBack,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.False(active);
        Assert.Equal(0, prefix);
        Assert.Equal(1, other);
        Assert.Equal(1, originalOwner);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not taint an untouched ordinary baseline merely because same-value SQL succeeded.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_ANativeNoOp_DoesNotBlockNewCompatibleCoverageOfTheUnchangedOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphHostNoOpTestModel.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await GraphHostSaveTestModel.InitializeOwnerAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `HostNoOpRulesA` (`Id`,`GraphId`,`Value`) VALUES (1,7,0)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `HostNoOpRulesB` (`Id`,`GraphId`,`Value`) VALUES (2,7,0)",
            cancellationToken);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var firstRule = await context
            .Set<GraphHostNoOpTestModel.RuleA>()
            .SingleAsync(cancellationToken);

        var secondRule = await context
            .Set<GraphHostNoOpTestModel.RuleB>()
            .SingleAsync(cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context
            .Entry(firstRule)
            .Property(row => row.Value)
            .IsModified = true;

        // Act
        var first = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        secondRule.Value = 1;
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var second = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var persisted = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1002'",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, first);
        Assert.Equal(2, second);
        Assert.Equal(1, persisted);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "UPDATE `HostNoOpRulesA`",
                StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Allows two controlled saves while the original ordinary RR baseline stays unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task Remove_TwoControlled_SavesPreserveActualOwnProgressInTheSameHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var first = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        context.Add(
            new NativeAccessRule
            {
                GraphId = 7,
                NodeId = 11,
                TenantId = 7,
            });

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var second = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var participates = await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .ContainsNodeAsync(11L, cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(2, second);
        Assert.True(participates);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private sealed class AuxiliaryFailureObservation : DbCommandInterceptor
    {
        internal Exception? NativeFailure { get; private set; }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("UPDATE `HostSaveSentinels`", StringComparison.OrdinalIgnoreCase))
            {
                NativeFailure = eventData.Exception;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HostVersionParameterMutation : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int Mutations { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && command.CommandText.Contains("UPDATE `HostSaveOwners`", StringComparison.OrdinalIgnoreCase))
            {
                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is string value
                        && value.StartsWith(
                            "state-",
                            StringComparison.Ordinal))
                    {
                        command.Parameters[index].Value = "changed-native-parameter";
                        Mutations++;
                        Armed = false;
                        break;
                    }
                }
            }

            return ValueTask.FromResult(result);
        }
    }
}

/// <summary>Keeps native Host-save fixture mapping and initialization in one test-owned place.</summary>
internal static class GraphHostSaveTestModel
{
    internal static async Task<NativeDatabase> CreateAsync(
        GraphDatabaseFixture fixture,
        string target,
        bool combined,
        CancellationToken cancellationToken,
        bool sourceUnion = false
    )
    {
        var database = await fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, combined, sourceUnion),
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await InitializeOwnerAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (101,7,11,7,1)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7)""",
            cancellationToken);

        return database;
    }

    internal static async Task InitializeOwnerAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        // WHY: This is Host-owned fixture initialization before any relevant transaction begins.
        // The selected native producer supplies its lifetime value; Graph does not generate Host stamps.
        // WHY: NativeGraphDefinitions also maps these nodes into the ordinary NativeGraphs
        // population. Its real parent row must exist before any shared NativeNode fixture row.
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        _ = await GraphHostLifetimeFixture.CreateAsync(context, "HostSaveLifetimes", cancellationToken);
        var lifetime = await GraphHostLifetimeFixture.NextAsync(context, "HostSaveLifetimes", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `HostSaveOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,{0},{1})""",
            new object[] { "state-" + lifetime.ToString(CultureInfo.InvariantCulture), lifetime },
            cancellationToken);
    }

    internal static NativeContext CreateSingleBatchContext(
        NativeDatabase database,
        IInterceptor observer
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider =>
            {
                provider.MaxBatchSize(1);
                provider.UseGraphs();
            });

        options.AddInterceptors(observer);
        var context = new NativeContext(options.Options)
        {
            Configuration = model => Configure(model, combined: false),
            UseAccessRuleFilter = true,
            TenantId = 7,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    internal static async Task AdvanceAsync(
        DbContext context,
        Owner owner,
        CancellationToken cancellationToken
    )
    {
        // WHY: The Host producer reserves a native nonreusing value. Graph treats its resulting
        // string as opaque and performs no parsing, incrementing or replacement generation.
        var value = await GraphHostLifetimeFixture.NextAsync(context, "HostSaveLifetimes", cancellationToken);
        owner.Revision = "state-" + value.ToString(CultureInfo.InvariantCulture);
    }

    internal static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    internal static void ConfigureOwner(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("HostSaveOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .Property(row => row.Revision)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<Sentinel>()
            .ToTable("HostSaveSentinels")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Sentinel>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Sentinel>()
            .Property(row => row.Value)
            .HasDefaultValue(0L);
    }

    internal static void Configure(
        ModelBuilder model,
        bool combined,
        bool sourceUnion = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureOwner(model);
        model
            .Entity<NativeAccessRule>()
            .ToTable("NativeAccessRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.NodeId,
                row.TenantId,
            });

        model.HasGraph<Graph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Owner>(source =>
            {
                source
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision);

                if (combined)
                {
                    source.HasIncarnation(row => row.Revision);
                }
                else
                {
                    source.HasIncarnation(row => row.Incarnation);
                }
            });

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "host-save",
                proof => proof
                    .FromInstance<Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<NativeAccessRule>(row => row.GraphId));

            if (sourceUnion)
            {
                // WHY: The native source consumes the first proof's Rule dependency while this
                // second real proof contributes its separately protected dependency range.
                graph.HasHostReadProof<long>(
                    "source-union",
                    proof => proof
                        .FromInstance<Owner>()
                        .Nodes<NativeNode>()
                        .Edges<NativeEdge>()
                        .Dependency<Sentinel>(row => row.Id));
            }
        });
    }

    /// <summary>Declares an ordinary graph whose actual source consumes the Host Rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Graph : GraphAccess<long, long>;

    /// <summary>Owns the Host's opaque application-managed revision and native lifetime value.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-prepared opaque revision.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets its Host-native sequence lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Records unrelated Host work preceding the graph save boundary.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Sentinel
    {
        /// <summary>Gets or sets the Host sentinel identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an ordinary unselected Host value.</summary>
        public long Value { get; set; }
    }
}

/// <summary>Uses independent dependency domains with one suitable mapped Host proof owner.</summary>
internal static class GraphHostNoOpTestModel
{
    internal static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        GraphHostSaveTestModel.ConfigureOwner(model);
        model
            .Entity<RuleA>()
            .ToTable("HostNoOpRulesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RuleB>()
            .ToTable("HostNoOpRulesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<GraphA>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<GraphHostSaveTestModel.Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "a",
                proof => proof
                    .FromInstance<GraphHostSaveTestModel.Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<RuleA>(row => row.GraphId));
        });

        model.HasGraph<GraphB>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<GraphHostSaveTestModel.Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "b",
                proof => proof
                    .FromInstance<GraphHostSaveTestModel.Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<RuleB>(row => row.GraphId));
        });
    }

    /// <summary>Declares the first independently covered dependency.</summary>
    public sealed class GraphA : GraphAccess<long, long>;

    /// <summary>Declares the second independently covered dependency.</summary>
    public sealed class GraphB : GraphAccess<long, long>;

    /// <summary>Provides the first explicit complete-writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleA
    {
        /// <summary>Gets or sets its actual physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped proof domain.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the field explicitly written with its current native value.</summary>
        public long Value { get; set; }
    }

    /// <summary>Provides the second explicit complete-writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleB
    {
        /// <summary>Gets or sets its actual physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped proof domain.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its independently changed field.</summary>
        public long Value { get; set; }
    }
}
