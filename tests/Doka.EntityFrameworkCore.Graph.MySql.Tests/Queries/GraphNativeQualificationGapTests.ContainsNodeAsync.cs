namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    [Theory]
    [MemberData(nameof(ProjectionCases))]
    public async Task ContainsNodeAsync_HasEntity_UsesItsOwnEfFilterAndScopeWithoutAnotherGraphsParticipationPredicate(
        string target,
        long middle,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        context.TenantId = 42;
        await SeedProjectionAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ParticipationGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodes(node => node.Key == 1 || node.Key == middle || node.Key == 7)
            .WhereTraversalNodeData<ProjectedHost>(host => host.Allowed && host.HostScope == 99);

        using var observation = database.Probe.Observe();

        // Act
        var populationExists = await graph.ContainsNodeAsync(middle, cancellationToken);
        var anotherGraphMember = await context
            .Graph<ProjectedHostGraph>()
            .InGraph(99)
            .Structural()
            .ContainsNodeAsync(900 + middle, cancellationToken);

        var readableHost = await context
            .Set<ProjectedHost>()
            .AnyAsync(host => host.StorageId == 100 + middle, cancellationToken);

        var route = await graph
            .PathsBetween(1, 7)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.True(populationExists);
        Assert.False(anotherGraphMember);
        Assert.Equal(middle is not (3 or 4), readableHost);
        Assert.Equal(
            expected
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            route.Outcome);

        if (expected)
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(route.Path);
            Assert.Equal(new long[] { 1, 2 }, path.Select(step => step.From.Key));
            Assert.Equal(new long[] { 2, 7 }, path.Select(step => step.To.Key));
        }
        else
        {
            Assert.Null(route.Path);
        }

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "`GapProjectedHosts`",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`HostScope`", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Parameters.Any(parameter =>
                parameter.Name.Contains("TenantId", StringComparison.Ordinal) && Equals(parameter.Value, 42L)));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
