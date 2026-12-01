namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofSaveTests
{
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
}
