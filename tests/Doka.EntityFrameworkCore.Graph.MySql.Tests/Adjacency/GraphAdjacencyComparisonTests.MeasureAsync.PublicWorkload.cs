namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Records setup, reads, local writes, actual Host saves, rebuild and complete stored state.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task MeasureAsync_PublicWorkload_PreservesResultsAndReportsWholeLayoutCosts(
        string target,
        string layout,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var edges = Edges(shape);
        var nodes = shape is "chain"
            ? 16
            : 8;

        var expectedHops = shape is "chain"
            ? nodes - 1
            : 5;

        List<NativeOperationMeasurement> stages = [];
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedAsync(context, nodes, edges, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: The same explicit transition budget selects the qualified workset reference on
        // both layouts; recursion versus workset cost must not be mislabeled an adjacency gain.
        var graph = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 });

        var configuredArc = GraphModelMapping
            .Get(context.Model, typeof(GraphLocalEdgeMutationTests.LocalGraph))
            .Adjacency
            ?.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc)
            .TableName;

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
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(1L, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(1L, nodes)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = nodes,
            Enabled = true,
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

        var hostShortcut = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        hostEdge.FromId = nodes;
        hostEdge.ToId = 1;
        var hostUpdated = await MeasureAsync(
            "host-replace-endpoints",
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

        var reverse = await MeasureAsync(
            "read-after-host-update",
            context,
            database,
            stages,
            operationCancellationToken => graph.CanReachAsync(nodes, 1L, operationCancellationToken),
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
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var workloadCommands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var plan = await ExplainCandidateAsync(
            context,
            workloadCommands,
            cancellationToken,
            requiredArc: configuredArc);

        var openReaders = database.Probe.OpenReaders;
        await transaction.CommitAsync(cancellationToken);
        var originalRows = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        _output.WriteLine(
            "ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Shape = shape,
                    Nodes = nodes,
                    OriginalEdges = edges.Length,
                    Seed = "fixed-literal-v1",
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    SchemaCommandCount = database.SchemaCommands.Count,
                    ReadView = "Host RepeatableRead; one explicit Host commit",
                    ServerCounterBoundary =
                        "same-session deltas; Questions/wire bytes include the ending SHOW STATUS probe",
                    MeasurementLimit = "diagnostic observations; no speed, allocation or byte thresholds",
                }));

        // Assert
        Assert.Equal(new ReadResult(true, false, expectedHops), cold);
        Assert.Equal(cold, warm);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(new ReadResult(true, false, 1), shortcut);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.True(hostEdge.StorageId > 0);
        Assert.Equal(shortcut, hostShortcut);
        Assert.Equal(1, hostUpdated);
        Assert.True(reverse);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold, final);
        Assert.Equal(edges.LongLength, originalRows);
        Assert.Equal(0, openReaders);
        Assert.NotNull(plan?.Plan);
        Assert.All(
            stages.Where(stage => stage.Name.Contains("read", StringComparison.Ordinal)),
            stage =>
            {
                Assert.Equal(0, stage.HostConstructions);
                Assert.Equal(0, stage.HostMaterializations);
            });

        Assert.Equal(
            layout is not "direct",
            configuredArc is not null
            && workloadCommands.Any(command =>
                command.Kind == "reader" && command.Sql.Contains(configuredArc, StringComparison.Ordinal)));
    }
}
