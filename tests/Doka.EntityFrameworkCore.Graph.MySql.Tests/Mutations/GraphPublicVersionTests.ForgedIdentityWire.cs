namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>
    /// A transported node version whose identity value has another wire type than the key column is rejected as an
    /// invalid request before any write.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ImportNodeVersion_IdentityValueOfAnotherWireType_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `VersionNodes` (`Id`) VALUES ('Alpha')", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var state = before.State;
        var identity = state.LogicalIdentity[0];
        var forged = new GraphVersionState(
            state.Role,
            state.Domain,
            state.Graph,
            state.Source,
            state.Address,
            state.Version,
            state.Incarnation,
            state.InstanceIncarnation,
            [identity with { Values = [new GraphVersionField(identity.Values[0].Property, 42L)] }],
            state.Kind);

        var transported = new GraphNodeVersion<long, string>(forged, before.Graph, "Alpha").Export();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            var imported = writer.ImportNodeVersion(transported);
            await writer
                .Node("Alpha")
                .IfVersion(imported)
                .EnsureAsync(cancellationToken);
        });

        var nodeCount = await host
            .Set<VersionNode>()
            .CountAsync(cancellationToken);

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, query.Reason);
        Assert.Equal(
            "The transported native coordinate is outside its declared closed provider representation.",
            query.Message);

        Assert.Equal(1, nodeCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
