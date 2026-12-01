namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Measures actual broad physical identities, retained generations and both coordinated writers.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(WidePhysicalLayouts))]
    public async Task MeasureAsync_WidePhysicalNodeAndOriginalKeys_UseTheRequestedProductiveLayout(
        string target,
        string layout,
        int nodes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        List<NativeOperationMeasurement> stages = [];
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, nodes, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100_000 });

        var descriptor = GraphModelMapping.Get(context.Model, typeof(WidePhysicalGraph));
        var first = WideNodeKey(1);
        var last = WideNodeKey(nodes);
        var shortcutKey = WideOriginalKey(nodes + 1);
        using var observation = database.Probe.Observe();

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var cold = await MeasureAsync(
            "cold-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddNamedEdgeAsync(
                    shortcutKey,
                    new EdgeInput<NativeCode>(first, last),
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var local = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(shortcutKey)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new WidePhysicalOriginal
        {
            GraphId = 7,
            Id = shortcutKey,
            From = first,
            To = last,
        };

        context.Add(hostEdge);
        var hostAdded = await MeasureAsync(
            "host-insert",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var host = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.Remove(hostEdge);
        var hostRemoved = await MeasureAsync(
            "host-delete",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var final = await MeasureAsync(
            "final-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var arc = descriptor.Adjacency?.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiArc);
        var plan = await ExplainCandidateAsync(
            context,
            commands,
            cancellationToken,
            "WidePhysicalOriginals",
            arc?.TableName);

        await transaction.CommitAsync(cancellationToken);
        var originalCount = await context
            .Set<WidePhysicalOriginal>()
            .LongCountAsync(cancellationToken);

        _output.WriteLine(
            "WIDE_IDENTITY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Nodes = nodes,
                    OriginalEdges = nodes - 1,
                    PhysicalNodeKey = "GraphId + full converted Unicode Id; no numeric node locator",
                    PhysicalOriginalKey = "GraphId + full converted Unicode Id; no numeric original locator",
                    KeyCharacters = first.Value.Length,
                    KeyUtf8Bytes = Encoding.UTF8.GetByteCount(first.Value),
                    Seed = "wide-physical-chain-v1",
                    SchemaCommands = database.SchemaCommands.Count,
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    ReadView = "one Host RepeatableRead transaction; explicit Host commit",
                    MeasurementBoundary = "diagnostic only; no hardware or load dependent pass/fail thresholds",
                }));

        // Assert
        Assert.True(cold.Reachable);
        Assert.False(cold.ReverseReachable);
        Assert.Equal(
            Enumerable
                .Range(1, nodes - 1)
                .Select(index => WideOriginalKey(index)
                    .Value),
            cold.Originals);

        Assert.Equal(cold.Originals, warm.Originals);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal([shortcutKey.Value], local.Originals);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(local.Originals, host.Originals);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold.Originals, final.Originals);
        Assert.Equal(nodes - 1, originalCount);
        Assert.Equal(
            layout is "nodes" or "both",
            descriptor.Adjacency?.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactNode) is true);

        Assert.Equal(
            layout is "originals" or "both",
            descriptor.Adjacency?.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactOriginal) is true);

        Assert.Equal(
            layout is not "direct",
            arc is not null
            && commands.Any(command =>
                command.Kind == "reader" && command.Sql.Contains(arc.TableName, StringComparison.Ordinal)));

        Assert.NotNull(plan?.Plan);
        Assert.All(indexes, index => Assert.Null(index.PrefixLength));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(
            stages.Where(stage => stage.Name.Contains("read", StringComparison.Ordinal)),
            stage =>
            {
                Assert.Equal(0, stage.HostConstructions);
                Assert.Equal(0, stage.HostMaterializations);
            });
    }
}
