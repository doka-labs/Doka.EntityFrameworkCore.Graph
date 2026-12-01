namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NodeAdmission_DoesNotChangeLiteralKindPopulationExistence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph
            .WhereTraversalNodes(node => node.Key.Kind == 1)
            .ContainsNodeAsync(new LiteralNodeKey(0, IdFor(42)), cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(LookupCases))]
    public async Task ContainsNodeAsync_SeparateNativeRoots_KeepKindAndScopeInPopulationLookup(
        string target,
        byte kind,
        int id,
        long source,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, source))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph.ContainsNodeAsync(new LiteralNodeKey(kind, IdFor(id)), cancellationToken);

        // Assert
        Assert.Equal(expected, exists);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_SingleFixedKindPopulationLookup_RejectsAnotherKindWithTheSameId(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRecursive,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedRecursiveAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralRecursiveGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var missing = await graph.ContainsNodeAsync(new LiteralNodeKey(1, IdFor(42)), cancellationToken);

        // Assert
        Assert.False(missing);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
