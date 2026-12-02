namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Compares broad converted Unicode keys while retaining narrow existing Host locators.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(LockCases))]
    public async Task MeasureAsync_BroadNativeKeys_PreserveConversionAndReportCompleteLayoutCosts(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        List<NativeOperationMeasurement> stages = [];
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureConverted(model);

                if (layout is not "direct")
                {
                    model.HasGraph<NativeConvertedGraph>(graph => graph.Adjacency(adjacency =>
                        ConfigureAdjacency(adjacency, layout)));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        for (var index = 1; index <= 8; index++)
        {
            var key = WideKey(index)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `ConvertedNodes` (`GraphId`, `Id`) VALUES (7, {key})",
                cancellationToken);
        }

        for (var index = 1; index < 8; index++)
        {
            var key = WideKey(index)
                .Value;

            var next = WideKey(index + 1)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `ConvertedEdges` (`GraphId`, `From`, `To`) VALUES (7, {key}, {next})",
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 });

        var configuredArc = GraphModelMapping
            .Get(context.Model, typeof(NativeConvertedGraph))
            .Adjacency
            ?.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc)
            .TableName;

        var first = WideKey(1);
        var last = WideKey(8);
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
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(first, last)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new NativeConvertedEdge
        {
            GraphId = 7,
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

        var hostShortcut = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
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
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var plan = await ExplainCandidateAsync(context, commands, cancellationToken, "ConvertedEdges", configuredArc);
        await transaction.CommitAsync(cancellationToken);
        _output.WriteLine(
            "ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Shape = "wide-unicode-chain",
                    Nodes = 8,
                    OriginalEdges = 7,
                    KeyCharacters = first.Value.Length,
                    KeyUtf8Bytes = Encoding.UTF8.GetByteCount(first.Value),
                    Seed = "fixed-literal-v1",
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    ReadView = "Host RepeatableRead; one explicit Host commit",
                    ServerCounterBoundary =
                        "same-session deltas; Questions/wire bytes include the ending SHOW STATUS probe",
                    MeasurementLimit = "diagnostic observations; no speed, allocation or byte thresholds",
                }));

        // Assert
        Assert.Equal(new ReadResult(true, false, 7), cold);
        Assert.Equal(cold, warm);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(new ReadResult(true, false, 1), shortcut);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(shortcut, hostShortcut);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold, final);
        Assert.NotNull(plan?.Plan);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
