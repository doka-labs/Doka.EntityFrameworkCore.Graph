namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
    /// <summary>Includes schema, source setup, builds, reads, both writers and every derived table/index.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task MeasureAsync_BroadPhysicalKeyLayouts_ReportTheSameCompletePublicWorkload(
        string target,
        string layout,
        int nodes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);

        // WHY: Sharing the actual native connection includes raw Graph ADO commands which EF interceptors miss.
        await using var nativeCommands = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<ComparisonContext>(
            options => new ComparisonContext(
                new DbContextOptionsBuilder<ComparisonContext>(options)
                    .ReplaceService<IModelCacheKeyFactory, ComparisonModelKey>()
                    .AddInterceptors(ComparisonProbe.Shared)
                    .Options,
                layout),
            sharedConnection: nativeCommands.Connection);

        var nativeSetupStart = nativeCommands.Capture();
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var schemaCommands = host.Commands.ToArray();
        var nativeSchema = nativeCommands
            .Capture()
            .Since(nativeSetupStart);

        var nativeSeedStart = nativeCommands.Capture();
        await SeedAsync(host, nodes, cancellationToken);
        var setupCommands = host.Commands.ToArray();
        var nativeSeed = nativeCommands
            .Capture()
            .Since(nativeSeedStart);

        var native = await database.ObserveAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<ComparisonGraph>()
            .InGraph(1L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100_000 });

        List<Stage> stages = [];

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                host,
                nativeCommands,
                stages,
                async callbackCancellationToken =>
                {
                    await graph
                        .Maintenance()
                        .RebuildAsync(callbackCancellationToken);

                    return true;
                },
                cancellationToken
            );
        }

        var cold = await MeasureAsync(
            "cold-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var warm = await MeasureAsync(
            "warm-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var first = NodeKey(1);
        var last = NodeKey(nodes);
        var shortcutKey = OriginalKey(nodes + 1);
        var added = await MeasureAsync(
            "local-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => graph
                .Mutations()
                .AddNamedEdgeAsync(
                    shortcutKey,
                    new EdgeInput<string>(first, last),
                    callbackCancellationToken),
            cancellationToken
        );

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var removed = await MeasureAsync(
            "local-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => graph
                .Mutations()
                .Edge(shortcutKey)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken
        );

        var hostOriginal = new ComparisonOriginal
        {
            Id = shortcutKey,
            Source = first,
            Target = last,
        };

        host.Add(hostOriginal);
        var hostAdded = await MeasureAsync(
            "host-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken =>
                host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        var hostShortcut = await MeasureAsync(
            "read-after-host-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        host.Remove(hostOriginal);
        var hostRemoved = await MeasureAsync(
            "host-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken =>
                host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                host,
                nativeCommands,
                stages,
                async callbackCancellationToken =>
                {
                    await graph
                        .Maintenance()
                        .RebuildAsync(callbackCancellationToken);

                    return true;
                },
                cancellationToken
            );
        }

        var final = await MeasureAsync(
            "final-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var tables = await TablesAsync(host, database.Target, cancellationToken);
        var indexes = await IndexesAsync(host, database.Target, cancellationToken);
        var nativeAllocation = await NativeAllocationAsync(host, database.Target, cancellationToken);
        var allCommands = host.Commands.ToArray();
        await transaction.CommitAsync(cancellationToken);
        _output.WriteLine(
            "PROVIDER_ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Native = native,
                    Layout = layout,
                    Nodes = nodes,
                    OriginalEdges = nodes - 1,
                    Seed = "portable-wide-physical-chain-v1",
                    PhysicalKeys = "full 136-character node and original key columns; no numeric locator",
                    SchemaCommandCount = schemaCommands.Length,
                    SeedCommandCount = setupCommands.Length - schemaCommands.Length,
                    NativeSchema = nativeSchema,
                    NativeSeed = nativeSeed,
                    Stages = stages,
                    Tables = tables,
                    Indexes = indexes,
                    NativeAllocation = nativeAllocation,
                    ReadView = ProviderTarget.MutationIsolation,
                    CommandBoundary =
                        "EF-observed fields exclude raw native commands; Native includes the shared connection",
                    MeasurementBoundary = "diagnostic only; no elapsed, allocation, RAM or throughput gates",
                }));

        // Assert
        Assert.True(cold.Reachable);
        Assert.False(cold.ReverseReachable);
        Assert.Equal(nodes - 1, cold.Reached);
        Assert.Equal(
            Enumerable
                .Range(1, nodes - 1)
                .Select(OriginalKey),
            cold.Originals);

        Assert.Equal(cold.Originals, warm.Originals);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal([shortcutKey], shortcut.Originals);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(shortcut.Originals, hostShortcut.Originals);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold.Originals, final.Originals);
        Assert.Equal(layout is "nodes" or "both", tables.Any(table => table.Table is "CompareAdjCompactNode"));
        Assert.Equal(
            layout is "originals" or "both",
            tables.Any(table => table.Table is "CompareAdjCompactOriginal"));

        Assert.Equal(
            layout is not "direct",
            allCommands.Any(command => command.Kind is "reader"
                && command.Sql.Contains("CompareAdjMultiArc", StringComparison.Ordinal)));

        Assert.Equal(
            (long)nodes - 1,
            tables.Single(table => table.Table is "CompareOriginals")
                .Rows);

        Assert.Equal(
            nodes,
            tables.Single(table => table.Table is "CompareNodes")
                .Rows);

        Assert.All(tables, table => Assert.False(string.IsNullOrWhiteSpace(table.Table)));

        if (database.Target.IsPostgres)
        {
            Assert.All(tables, table => Assert.False(string.IsNullOrWhiteSpace(table.Schema)));
        }

        if (database.Target.IsPostgres
            || database.Target.IsSqlite)
        {
            Assert.All(stages, stage => Assert.True(stage.Native.Starts > 0));
        }

        if (database.Target.IsPostgres)
        {
            Assert.All(
                stages,
                stage =>
                {
                    Assert.Equal(stage.Native.Starts, stage.Native.Stops);
                    Assert.Equal(0L, stage.Native.Failures);
                });
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
