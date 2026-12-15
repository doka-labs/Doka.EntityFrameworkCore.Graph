namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofSaveTests
{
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            .SingleAsync(row => row.Id == 9, cancellationToken);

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
                async callbackCancellationToken => _ = await context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    callbackCancellationToken),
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
        var first = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        secondRule.Value = 1;
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var second = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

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
            command => command.Sql.Contains("UPDATE `HostNoOpRulesA`", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
