namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>
    /// Uses actual nonlocal source protection and a Host-native producer for selected-proof mutations.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ToString_PublicSelectedProofMutation_ConsumesActualRuleClosureAndNativeSuccessor(
        string target,
        bool remove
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
        await SeedProofAsync(host, advance: true, cancellationToken);

        if (remove)
        {
            await SeedOriginalAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var outcome = remove
            ? (await writer
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken)).Outcome.ToString()
            : (await writer.AddEdgeAsync(1L, 2L, cancellationToken)).Outcome.ToString();

        var after = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var lifetime = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Incarnation)
            .SingleAsync(cancellationToken);

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            remove
                ? nameof(GraphRemoveOutcome.Removed)
                : nameof(GraphAddOutcome.Added),
            outcome);

        Assert.NotEqual(before, after);
        Assert.Equal(1001L, lifetime);
        Assert.Equal(
            remove
                ? 0
                : 1,
            count);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Verifies selected-proof no-ops without changing the native proof or dispatching original DML.</summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ToString_PublicSelectedProofNoop_KeepsTheActualPredecessor(
        string target,
        bool present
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
        await SeedProofAsync(host, advance: true, cancellationToken);

        if (present)
        {
            await SeedOriginalAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var outcome = present
            ? (await writer.AddEdgeAsync(1L, 2L, cancellationToken)).Outcome.ToString()
            : (await writer
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken)).Outcome.ToString();

        var after = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            present
                ? nameof(GraphAddOutcome.AlreadyPresent)
                : nameof(GraphRemoveOutcome.AlreadyAbsent),
            outcome);

        Assert.Equal(before, after);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                    .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
