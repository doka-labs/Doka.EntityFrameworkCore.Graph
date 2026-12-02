namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_Offset_SeekAndPreSliceCountShareUniqueNativeOrder(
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

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        var shortened = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.PositionAt(0), SeekDirection.Forward, 2),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 2),
            cancellationToken);

        var end = await query.ToPageAsync(
            new GraphPageRequest.Seek(null, SeekDirection.Backward, 2),
            cancellationToken);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(100, 20, true), cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, first.Items);
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(new long[] { 2, 3 }, shortened.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(new long[] { 5, 6 }, end.Items);
        Assert.Equal(6, first.TotalCount);
        Assert.Equal(6, next.TotalCount);
        Assert.Null(previous.TotalCount);
        Assert.Empty(empty.Items);
        Assert.Equal(6, empty.TotalCount);
        Assert.Null(empty.Before);
        Assert.Null(empty.After);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ProofFreeFixedInstance_SupportsOffsetAndImportedSeekPositions(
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
                model.HasGraph<FixedPagingGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .AllowSelfEdges()
                        .FixedInstance(7L);

                    graph.Nodes<NativeNode>(node => node.HasNodeKey(row => row.Id));
                    graph.Edges<NativeEdge>(edge => edge
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<FixedPagingGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var position = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 2),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, first.Items);
        Assert.Equal(6, first.TotalCount);
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_HiddenProjectionKeys_PreserveNullCollationAndDescendingSeekSemantics(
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
        var nodes = await context
            .Set<NativeNode>()
            .OrderBy(node => node.Id)
            .ToListAsync(cancellationToken);

        string?[] names = [null, "alpha", "ALPHA", "beta", "Beta", "z"];

        for (var index = 0; index < nodes.Count; index++)
        {
            nodes[index].Payload = names[index];
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var root = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Join(
                context
                    .Set<NativeNode>()
                    .Where(node => node.GraphId == 7),
                node => node.Key,
                host => host.Id,
                (node, host) => new
                {
                    node.Key,
                    Name = host.Payload,
                });

        var query = root
            .OrderBy(row => row.Name)
            .Select(row => row.Name);

        var descending = root
            .OrderByDescending(row => row.Name)
            .Select(row => row.Name);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 3), cancellationToken);
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 3),
            cancellationToken);

        var prior = await query.ToPageAsync(
            new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 2),
            cancellationToken);

        var reverse = await descending.ToPageAsync(new GraphPageRequest.Offset(0, 3), cancellationToken);
        var reverseNext = await descending.ToPageAsync(
            new GraphPageRequest.Seek(reverse.After, SeekDirection.Forward, 3),
            cancellationToken);

        // Assert
        Assert.Equal(new[] { null, "alpha", "ALPHA" }, first.Items);
        Assert.Equal(s_expectedStringBetaBetaZ, next.Items);
        Assert.Equal(s_expectedStringAlphaAlpha, prior.Items);
        Assert.Equal(s_expectedStringZBetaBeta, reverse.Items);
        Assert.Equal(new[] { "alpha", "ALPHA", null }, reverseNext.Items);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ZeroSizePage_StillValidatesRequiredAnchorAndPreservesTotal(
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

        // Act
        var page = await scope.Nodes.ToPageAsync(new GraphPageRequest.Offset(0, 0, true), cancellationToken);
        var failure = await Record.ExceptionAsync(() => scope
            .ReachableFrom(999)
            .Where(_ => false)
            .ToPageAsync(new GraphPageRequest.Offset(0, 0), cancellationToken));

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(6, page.TotalCount);
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ReplacementCases))]
    public async Task ToPageAsync_LongOffset_ComposesActualNativeAndFinalHostPostprocessors(
        string target,
        int replacement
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
        await using var context = new NativeContext(ReplacementOptions(database, replacement))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Join(
                context
                    .Set<NativeNode>()
                    .Where(row => row.GraphId == 7)
                    .TagWith("host-page-tag"),
                node => node.Key,
                row => row.Id,
                (node, row) => row.Payload);

        using var observation = database.Probe.Observe();

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 2, true), cancellationToken);

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(6, page.TotalCount);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("OFFSET", StringComparison.Ordinal)
                && command.Parameters.Any(parameter => parameter.Value is long.MaxValue));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "host-page-tag",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "__doka_graph_long_offset_1",
                    StringComparison.Ordinal)
                || command.Sql.Contains("doka-graph-long-offset-1", StringComparison.Ordinal));

        if (replacement != 0)
        {
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.Contains(
                    "host-factory-witness",
                    StringComparison.Ordinal));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
