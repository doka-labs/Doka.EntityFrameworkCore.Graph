namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_Bootstrap_CreatesOnlyAnUnvalidatedOwnedTargetAndRollbackInvalidatesItsHandle(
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
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `GuardScopes` SET `Sentinel` = 11 WHERE `Graph` = 7",
            cancellationToken);

        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        var primary = new InvalidOperationException("The independent rebuild consumer rejected its population.");

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var targetGeneration = protection.GenerationState.TargetGeneration;
        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        var active = protection.GenerationState.ActiveGeneration;
        await frame.CompensateAsync(primary, cancellationToken);
        var rollback = protection.ReconcileRollback();
        var stale = Record.Exception(protection.Validate);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(host, binding.Descriptor, GraphAdjacencyTableRole.Scope, cancellationToken);
        var generations = await CountRoleAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.Generation,
            cancellationToken);

        var sentinel = await ScalarAsync(
            host,
            "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
            cancellationToken);

        // Assert
        Assert.Equal(1UL, targetGeneration);
        Assert.Equal(0L, coverage);
        Assert.Null(active);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, rollback);
        Assert.IsType<InvalidOperationException>(stale);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(11L, sentinel);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(Dispatches))]
    public async Task BootstrapAsync_FailedBootstrap_KeepsPossibleDispatchOnTheOriginalBoundaryBeforeAnyHandleReturns(
        string target,
        bool afterDispatch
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

        var fault = new HeaderInsertFault(afterDispatch);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                s_scope,
                cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(host, binding.Descriptor, GraphAdjacencyTableRole.Scope, cancellationToken);

        // Assert
        Assert.True(fault.Triggered);
        Assert.Same(fault.Failure, failure);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0L, headers);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(failure!));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_Bootstrap_AllocatesAfterEveryRetainedGenerationWithoutActivatingOrClaimingCoverage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var next = await ScalarAsync(
            host,
            $$"""SELECT `NextGeneration` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)}}""",
            cancellationToken);

        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }} WHERE `Generation` = 3
            """,
            cancellationToken);

        var generations = protection.GenerationState.Generations.ToArray();
        var active = protection.GenerationState.ActiveGeneration;
        var targetGeneration = protection.GenerationState.TargetGeneration;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(s_expectedUlong1Ul2Ul3Ul, generations);
        Assert.Equal(2UL, active);
        Assert.Equal(3UL, targetGeneration);
        Assert.Equal(4L, next);
        Assert.Equal(0L, coverage);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_ARolledBackUnpublishedTargetNumber_RequiresFreshAuthorityEvenWhenReissued(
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
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var firstExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var firstFacts = new MySqlGraphMutationBoundary();
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        var primary = new InvalidOperationException("The first unactivated target was rejected.");

        // Act
        using var oldProtection = await MySqlGraphWriteProtection.BootstrapAsync(
            firstFrame,
            binding,
            s_scope,
            cancellationToken);

        var discarded = oldProtection.GenerationState.TargetGeneration;
        await firstFrame.CompensateAsync(primary, cancellationToken);
        var rollback = oldProtection.ReconcileRollback();

        // WHY: Close the rolled-back or first frame before testing fresh-generation authority or the independent
        // second owner.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();
        Exception? stale;
        int staleCommands;

        using (database.Probe.Observe())
        {
            stale = Record.Exception(oldProtection.BeforeEffect);
            staleCommands = database.Probe.Commands.Count;
        }

        var secondFacts = new MySqlGraphMutationBoundary();
        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var secondFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            secondExecution,
            secondFacts,
            cancellationToken);

        using var fresh = await MySqlGraphWriteProtection.BootstrapAsync(
            secondFrame,
            binding,
            s_scope,
            cancellationToken);

        fresh.RequireOperation(binding);
        var reissued = fresh.GenerationState.TargetGeneration;
        var active = fresh.GenerationState.ActiveGeneration;
        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        await secondFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await secondFrame.DisposeAsync();

        // Assert
        Assert.Equal(1UL, discarded);
        Assert.Equal(discarded, reissued);
        Assert.NotSame(firstFrame, secondFrame);
        Assert.NotSame(firstFacts, secondFacts);
        Assert.NotEqual(firstFrame.MarkerName, secondFrame.MarkerName);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, rollback);
        Assert.IsType<InvalidOperationException>(stale);
        Assert.Equal(0, staleCommands);
        Assert.Null(active);
        Assert.Equal(0L, coverage);
        Assert.Same(primary, firstFacts.PrimaryFailure);
        Assert.True(firstFacts.EffectsMayHaveDispatched);
        Assert.True(secondFacts.EffectsMayHaveDispatched);
        Assert.True(secondFacts.CompletionValidated);
        Assert.False(firstFacts.CompletionValidated);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_ABootstrapGenerationAboveSignedLong_KeepsItsFullUnsignedNativeValue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding
            .HostBinding;

        var role = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Scope);
        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("NextGeneration")!
            .GetRelationalTypeMapping();

        const ulong next = long.MaxValue + 1UL;
        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} SET `NextGeneration` = @next
            """,
            [new MySqlGraphParameter("next", mapping, next, false)],
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var targetGeneration = protection.GenerationState.TargetGeneration;
        ulong actual;
        ulong following;

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            $$"""
            SELECT `TargetGeneration`, `NextGeneration` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }}
            """,
            [],
            cancellationToken))
        {
            await reader.DbDataReader.ReadAsync(cancellationToken);
            actual = reader.DbDataReader.GetFieldValue<ulong>(0);
            following = reader.DbDataReader.GetFieldValue<ulong>(1);
        }

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(next, targetGeneration);
        Assert.Equal(next, actual);
        Assert.Equal(next + 1UL, following);
        Assert.Equal(2UL, protection.GenerationState.ActiveGeneration);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }
}
