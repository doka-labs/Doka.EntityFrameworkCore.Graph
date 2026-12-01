namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationRollbackTests
{
    /// <summary>Uses an uncanceled cleanup path after the actual insertion consumed the forward token.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_CancellationAfterActualInsert_RestoresTheCompleteOriginalUnit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new AfterOriginalEffect(
            false,
            () =>
            {
                // WHY: The awaited native mutation invokes this interceptor before the cancellation source leaves
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                forward.Cancel();

                // WHY: The awaited native mutation invokes this interceptor before the cancellation source leaves
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                forward.Token.ThrowIfCancellationRequested();
            });

        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        interceptor.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, forward.Token));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(forward.Token, canceled.CancellationToken);
        Assert.Equal(1, interceptor.ObservedEffects);
        Assert.Equal(0, count);
        Assert.Equal("host-before", sentinel);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(canceled))
                .Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Retains an actual typed getter failure before the first authoritative write.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicTypedGetterFailure_NeverDispatchesHypotheticalCreation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var original = new InvalidOperationException("Injected public typed getter failure.");
        var input = new GraphLocalEdgeMutationTests.OptionalValues(2) { Failure = original };
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(GraphLocalEdgeMutationTests.OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(
            new EdgeInput<long>(1L, 2L),
            input,
            cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, input.PayloadReads);
        Assert.Equal(0, input.TenantReads);
        Assert.Equal(0, count);
        Assert.Equal(
            GraphRollbackDisposition.NoRollbackNeededHostUsable,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(original))
                .Disposition);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rejects the missing Host boundary before writing or automatically saving Host entities.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicMutation_RequiresTheActualCompatibleHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, count);
        Assert.Null(host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Restores an actual trigger-produced Host proof together with its failed original insertion.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_SelectedProofPostinsertCallbackFailure_RestoresTheSameNativePredecessor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, cancellationToken);
        var original = new InvalidOperationException("Injected callback after native proof-producing insertion.");
        var interceptor = new AfterOriginalEffect(false, () => throw original);
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await host
            .Set<GraphLocalEdgeMutationTests.LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        interceptor.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var after = await host
            .Set<GraphLocalEdgeMutationTests.LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, interceptor.ObservedEffects);
        Assert.Equal(1, interceptor.LastAffected);
        Assert.Equal(before, after);
        Assert.Equal(0, count);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(original));
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
