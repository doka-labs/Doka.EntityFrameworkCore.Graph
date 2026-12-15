namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_Direct_ReverseAndGraphCompositionShareTheActualReadOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var incoming = await scope
            .IncomingNeighborsOf(4)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var outgoing = await scope
            .OutgoingEdgesOf(1)
            .Select(edge => edge.Target)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var reverse = await scope
            .ReachableTo(4)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var composed = await scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var oriented = await scope
            .IncomingOrientedEdgesOf(4)
            .Where(step => step.IsReversed && step.From.Key == 4)
            .OrderBy(step => step.To.Key)
            .Select(step => new
            {
                Node = step.To.Key,
                step.Edge.Source,
                step.Edge.Target,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 4, 5 }, incoming);
        Assert.Equal(new long[] { 2, 3 }, outgoing);
        Assert.Equal(new long[] { 1, 2, 3, 5 }, reverse);
        Assert.Equal(new long[] { 2, 3, 4, 5 }, composed);
        Assert.Equal(new long[] { 2, 4, 5 }, oriented.Select(step => step.Node));
        Assert.All(
            oriented,
            step =>
            {
                Assert.Equal(step.Node, step.Source);
                Assert.Equal(4, step.Target);
            });

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_EmptyOutput_StillValidatesRequiredAnchorsAndReleasesNativeTables(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => scope
            .ReachableFrom(999)
            .Where(_ => false)
            .ToListAsync(cancellationToken));

        var stillUsable = await scope.Nodes.AnyAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.True(stillUsable);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal)),
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE",
                StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_ConvertedNativeKeys_KeepCollationDeduplicationAndStoredRepresentatives(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Fin"),
                });

            seed.Add(
                new NativeConvertedEdge
                {
                    GraphId = 7,
                    From = new NativeCode("Caf\u00e9"),
                    To = new NativeCode("Fin"),
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var result = await scope
            .ReachableFrom(new[] { new NativeCode("CAFE"), new NativeCode("Caf\u00e9") })
            .ToListAsync(cancellationToken);

        var population = await scope
            .Nodes
            .Where(node => node.Key == new NativeCode("FIN"))
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new NativeCode("Fin"),
            Assert.Single(result)
                .Key);

        Assert.Equal(
            new NativeCode("Fin"),
            Assert.Single(population)
                .Key);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_Host_JoinAndExplicitEntityProjectionKeepFiltersAndNoTracking(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph
                    => graph.Nodes<NativeNode>(node => node.HasEntity(row => row)));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var host = context
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Enabled)
            .Select(row => new
            {
                row.Id,
                row.Payload,
            });

        // Act
        var joined = await scope
            .Nodes
            .Join(
                host,
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Payload,
                })
            .Where(row => row.Key > 3)
            .OrderBy(row => row.Key)
            .ToListAsync(cancellationToken);

        var entities = await scope
            .Nodes
            .Where(node => node.Key == 6)
            .SelectEntities<NativeNode>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 4, 5, 6 }, joined.Select(row => row.Key));
        Assert.Equal(
            6,
            Assert.Single(entities)
                .Id);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
