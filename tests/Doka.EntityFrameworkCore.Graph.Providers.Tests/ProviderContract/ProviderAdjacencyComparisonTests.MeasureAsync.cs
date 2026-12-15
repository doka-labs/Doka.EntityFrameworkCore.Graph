namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Includes schema, source setup, builds, reads, both writers and every derived table/index.</summary>
    [Theory]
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
        await using var host = CreateMeasuredHost(database, layout, nativeCommands);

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
                RebuildOperation(graph),
                cancellationToken);
        }

        var cold = await MeasureAsync(
            "cold-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken);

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
                .AddNamedEdgeAsync(shortcutKey, new EdgeInput<string>(first, last), callbackCancellationToken),
            cancellationToken);

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => graph
                .Mutations()
                .Edge(shortcutKey)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken);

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
            callbackCancellationToken
                => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        var hostShortcut = await MeasureAsync(
            "read-after-host-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken);

        host.Remove(hostOriginal);
        var hostRemoved = await MeasureAsync(
            "host-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken
                => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                host,
                nativeCommands,
                stages,
                RebuildOperation(graph),
                cancellationToken);
        }

        var final = await MeasureAsync(
            "final-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken);

        var tables = await TablesAsync(host, database.Target, cancellationToken);
        var indexes = await IndexesAsync(host, database.Target, cancellationToken);
        var nativeAllocation = await NativeAllocationAsync(host, database.Target, cancellationToken);
        var allCommands = host.Commands.ToArray();
        await transaction.CommitAsync(cancellationToken);
        WriteComparisonReport(
            target,
            native,
            layout,
            nodes,
            schemaCommands.Length,
            setupCommands.Length - schemaCommands.Length,
            nativeSchema,
            nativeSeed,
            stages,
            tables,
            indexes,
            nativeAllocation);

        // Assert
        AssertMeasuredReads(
            cold,
            warm,
            shortcut,
            hostShortcut,
            final,
            shortcutKey,
            nodes);

        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(1, hostRemoved);
        AssertMeasuredStorage(tables, allCommands, layout, nodes);
        AssertNativeStages(database.Target, tables, stages);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static ComparisonContext CreateMeasuredHost(
        ProviderDatabase database,
        string layout,
        ProviderNativeCommandProbe nativeCommands
    ) => database.CreateContext<ComparisonContext>(
        options => new ComparisonContext(
            new DbContextOptionsBuilder<ComparisonContext>(options)
                .ReplaceService<IModelCacheKeyFactory, ComparisonModelKey>()
                .AddInterceptors(ComparisonProbe.Shared)
                .Options,
            layout),
        sharedConnection: nativeCommands.Connection);

    private static Func<CancellationToken, Task<bool>> RebuildOperation(
        GraphScope<long, string, string> graph
    ) => async callbackCancellationToken =>
    {
        await graph
            .Maintenance()
            .RebuildAsync(callbackCancellationToken);

        return true;
    };

    private void WriteComparisonReport(
        string target,
        ProviderNativeFacts native,
        string layout,
        int nodes,
        int schemaCommandCount,
        int seedCommandCount,
        ProviderNativeCommandProbe.Sample nativeSchema,
        ProviderNativeCommandProbe.Sample nativeSeed,
        List<Stage> stages,
        TableFootprint[] tables,
        string[] indexes,
        object nativeAllocation
    ) => _output.WriteLine(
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
                SchemaCommandCount = schemaCommandCount,
                SeedCommandCount = seedCommandCount,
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

    private static void AssertMeasuredReads(
        ReadResult cold,
        ReadResult warm,
        ReadResult shortcut,
        ReadResult hostShortcut,
        ReadResult final,
        string shortcutKey,
        int nodes
    )
    {
        Assert.True(cold.Reachable);
        Assert.False(cold.ReverseReachable);
        Assert.Equal(nodes - 1, cold.Reached);
        Assert.Equal(
            Enumerable
                .Range(1, nodes - 1)
                .Select(OriginalKey),
            cold.Originals);

        Assert.Equal(cold.Originals, warm.Originals);
        Assert.Equal([shortcutKey], shortcut.Originals);
        Assert.Equal(shortcut.Originals, hostShortcut.Originals);
        Assert.Equal(cold.Originals, final.Originals);
    }

    private static void AssertMeasuredStorage(
        TableFootprint[] tables,
        Command[] allCommands,
        string layout,
        int nodes
    )
    {
        Assert.Equal(layout is "nodes" or "both", tables.Any(table => table.Table is "CompareAdjCompactNode"));
        Assert.Equal(layout is "originals" or "both", tables.Any(table => table.Table is "CompareAdjCompactOriginal"));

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
    }

    private static void AssertNativeStages(
        ProviderTarget target,
        TableFootprint[] tables,
        List<Stage> stages
    )
    {
        if (target.IsPostgres)
        {
            Assert.All(tables, table => Assert.False(string.IsNullOrWhiteSpace(table.Schema)));
        }

        if (target.IsPostgres
            || target.IsSqlite)
        {
            Assert.All(stages, stage => Assert.True(stage.Native.Starts > 0));
        }

        if (target.IsPostgres)
        {
            Assert.All(
                stages,
                stage =>
                {
                    Assert.Equal(stage.Native.Starts, stage.Native.Stops);
                    Assert.Equal(0L, stage.Native.Failures);
                });
        }
    }
}
