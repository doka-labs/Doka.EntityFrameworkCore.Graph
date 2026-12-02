namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Freezes native selections and deletes logical identities rather than physical orientations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveAsync_SelectedDeletion_CombinesReferenceAndHostDataPredicates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(
                new EdgeInput<long>(1, 2),
                new ContractData("remove", 11),
                cancellationToken);

        var retained = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(
                new EdgeInput<long>(1, 2),
                new ContractData("retain", 22),
                cancellationToken);

        var selection = writer
            .EdgesWhere(edge => edge.Source == 1)
            .WhereData<ContractEdge>(edge => edge.Weight < 20);

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, receipt.Removed);
        Assert.Equal(
            retained.Key,
            Assert.Single(stored)
                .Key);
    }

    /// <summary>
    /// Restrict rejects incident originals while explicit detach removes only the addressed participation.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveAsync_PublicNodeRestrictAnd_DetachPreserveUnrelatedNodesAndOriginals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), cancellationToken);
        var retained = await writer.CreateEdgeAsync(new EdgeInput<long>(2, 3), cancellationToken);

        // Act
        var restricted = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveAsync(cancellationToken));

        var detached = await writer
            .Node(1L)
            .DetachAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var edges = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(restricted)
                .Reason);

        Assert.Equal(GraphRemoveOutcome.Removed, detached.Outcome);
        Assert.Equal([2L, 3L], nodes);
        Assert.Equal(retained.Key, Assert.Single(edges));
    }
}
