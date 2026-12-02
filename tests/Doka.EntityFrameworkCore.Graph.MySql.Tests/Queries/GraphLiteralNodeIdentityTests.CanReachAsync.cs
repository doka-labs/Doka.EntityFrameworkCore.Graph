namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    [Theory]
    [MemberData(nameof(PathCases))]
    public async Task CanReachAsync_SeparateNativeRoots_KeepKindInTemporaryOrInstalledReachabilityFrontiers(
        string target,
        bool installed,
        byte fromKind,
        int fromId,
        byte toKind,
        int toId,
        int hops
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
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

        var from = new LiteralNodeKey(fromKind, IdFor(fromId));
        var to = new LiteralNodeKey(toKind, IdFor(toId));
        var workset = GraphModelMapping.Get(context.Model, typeof(LiteralNativeGraph))
            .Workset;

        var query = context.Model.FindEntityType(workset.NodeEntityName)!;
        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 })
            .CanReachAsync(from, to, cancellationToken);

        // Assert
        Assert.Equal(hops >= 0, reachable);
        Assert.Equal(typeof(byte), query.FindProperty("K0")!.ClrType);
        Assert.Equal(typeof(Guid), query.FindProperty("K1")!.ClrType);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                installed
                    ? "LiteralWork"
                    : "CREATE TEMPORARY TABLE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("K0", StringComparison.Ordinal)
                && command.Sql.Contains("K1", StringComparison.Ordinal));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_SingleFixedKindRecursion_RetainsEveryCanonicalCoordinate(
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
        var found = await graph.CanReachAsync(
            new LiteralNodeKey(0, IdFor(42)),
            new LiteralNodeKey(0, IdFor(43)),
            cancellationToken);

        // Assert
        Assert.True(found);
        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("N0", StringComparison.Ordinal)
                && command.Sql.Contains("N1", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("CREATE TEMPORARY", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_SingleFixedKindRecursion_RejectsAnotherKindAsARequiredStart(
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
        var error = await Record.ExceptionAsync(() => graph.CanReachAsync(
            new LiteralNodeKey(1, IdFor(42)),
            new LiteralNodeKey(0, IdFor(43)),
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(error)
                .Role);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
