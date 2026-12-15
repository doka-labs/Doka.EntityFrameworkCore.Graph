namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Preserves a genuine native snapshot conflict and reports its completed whole-Host abort.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProof_PreservesActualNativeSnapshotConflictAndHostAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        var capture = new NativeOwnerFailure();
        await using var host = database.CreateContext(interceptor: capture);
        await SeedProofAsync(host, advance: true, cancellationToken);
        var originalSentinel = await SentinelNodePayloads(host)
            .SingleAsync(cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        }

        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        var graph = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        capture.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(() => graph.AddEdgeAsync(1L, 2L, cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                host,
                writer,
                "SELECT `Id` FROM `LocalProofOwners` WHERE `Id`=7 FOR UPDATE",
                async callbackCancellationToken => _ = await graph.AddEdgeAsync(1L, 2L, callbackCancellationToken),
                cancellationToken);

        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
        var sentinel = await SentinelNodePayloads(host)
            .SingleAsync(cancellationToken);

        // Assert
        // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        Assert.True(failure is MySqlException, failure?.ToString());
        var native = Assert.IsType<MySqlException>(failure);
        AssertSnapshotConflict(native, database.Target.IsMariaDb);
        Assert.Same(capture.Failure, native);
        Assert.Equal(1, capture.Failures);
        Assert.Contains("LocalProofOwners", capture.Sql, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", capture.Sql, StringComparison.Ordinal);
        Assert.Equal(
            GraphRollbackDisposition.HostAlreadyRolledBack,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(native))
                .Disposition);

        Assert.Equal("state-1001", baseline);
        Assert.False(active);
        Assert.Equal(originalSentinel, sentinel);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Rolls back a verified original insertion when its required native proof does not advance.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProofWithoutActualNativeSuccessor_CannotPublishAReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(0, count);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(rejected))
                .Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Requires an actual closed dependency domain before original DML, including omitted defaults.</summary>
    [Theory]
    [MemberData(nameof(AffectedDomainCases))]
    public async Task AddEdgeAsync_PublicSelectedProof_QualifiesKnownAndUnknownAffectedDomainsBeforeOriginalDml(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProofWithEdgeDependency,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        var input = new OptionalValues(
            mode == 0
                ? 0
                : 2,
            suppliedTenant: mode == 2
                ? 7L
                : 0L);

        GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>? receipt = null;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => receipt = await writer
            .WithData(OptionalData)
            .AddEdgeAsync(new EdgeInput<long>(1L, 2L), input, cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        if (mode == 2)
        {
            Assert.Null(failure);
            Assert.Equal(
                GraphAddOutcome.Added,
                Assert.IsType<GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>>(receipt)
                    .Outcome);

            Assert.Equal(1, count);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(receipt);
            Assert.Equal(0, count);
            Assert.DoesNotContain(
                database.Probe.Commands,
                command => command.Sql.StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static IQueryable<string?> SentinelNodePayloads(
        DbContext host
    ) => host
        .Set<NativeNode>()
        .Where(row => row.Id == 3L)
        .Select(row => row.Payload);

    private static void AssertSnapshotConflict(
        MySqlException native,
        bool isMariaDb
    )
    {
        Assert.Equal(
            isMariaDb
                ? 1020
                : 1213,
            native.Number);

        Assert.Equal(
            isMariaDb
                ? "HY000"
                : "40001",
            native.SqlState);
    }
}
