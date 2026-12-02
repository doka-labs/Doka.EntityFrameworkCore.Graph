namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>
    /// Preserves native principal values for joined endpoints, direct aliases and selected literal families.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndpointBindings))]
    public async Task PutTargetOriginalAsync_ActualEndpointBindings_PreserveTheSelectedFamilyAndNativePrincipalValues(
        string target,
        string layout,
        bool named,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken, mode: mode);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        await SeedTargetNodesAsync(protection, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        var before = FixtureRetained(execution);

        using var observation = database.Probe.Observe();

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var arcs = await ReadArcsAsync(host, binding.Descriptor, cancellationToken);
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var selected = layout is "nodes" or "both"
            ? await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
                }} WHERE `N0` = 3
                """,
                cancellationToken)
            : await ScalarAsync(
                host,
                $$"""SELECT COUNT(*) FROM {{Table(host, binding.Descriptor, role)}} WHERE `F0` = 3 AND `T0` = 3""",
                cancellationToken);

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, arcs.Count);
        Assert.Equal(new ArcRow(0, FirstName, SecondName, (byte)EdgeKind.Undirected), arcs[0]);
        Assert.Equal(new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected), arcs[1]);
        Assert.Equal(
            layout is "nodes" or "both"
                ? 3
                : 2,
            selected);

        Assert.Equal(before, after);

        if (mode is "joined")
        {
            Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey!.BindingKind);
            Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.TargetKey!.BindingKind);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
    }

    /// <summary>
    /// Resolves mapped text and numeric structural kinds through native declared comparisons.
    /// </summary>
    [Theory]
    [MemberData(nameof(MappedKinds))]
    public async Task PutTargetOriginalAsync_CustomMappedKindConstants_AreComparedNativelyBeforeDerivingOrientations(
        string target,
        string layout,
        bool named,
        string mode,
        bool directed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            layout,
            named,
            false,
            cancellationToken,
            mode: mode,
            directed: directed);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        await SeedTargetNodesAsync(protection, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var actual = await ReadArcsAsync(host, binding.Descriptor, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            directed
                ? 1
                : 2,
            actual.Count);

        Assert.Equal(
            new ArcRow(
                0,
                FirstName,
                SecondName,
                (byte)(directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected)),
            actual[0]);

        if (!directed)
        {
            Assert.Equal(new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected), actual[1]);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Stores the actual compiler-selected narrow Host anchors when requested compact maps are elided.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PutTargetOriginalAsync_ElidedCompaction_StoresActualNarrowHostAnchorsInsteadOfLogicalKeyValues(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("StoreNarrow_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await NativeDatabase.InsertMappedFixtureRowAsync(host, new NativeGraphInstance { Id = 7 }, cancellationToken);
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeNode
            {
                StorageId = 11,
                GraphId = 7,
                Id = 21,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeNode
            {
                StorageId = 12,
                GraphId = 7,
                Id = 22,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeEdge
            {
                StorageId = 31,
                GraphId = 7,
                FromId = 21,
                ToId = 22,
                Enabled = true,
            },
            cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var from = await ScalarAsync(
            host,
            $$"""SELECT `F0` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)}}""",
            cancellationToken);

        var to = await ScalarAsync(
            host,
            $$"""SELECT `T0` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)}}""",
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(11, from);
        Assert.Equal(12, to);
        Assert.Equal(1, count);
        Assert.DoesNotContain(
            binding.Descriptor.Adjacency!.Tables,
            table =>
                table.Role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Uses the fixed unmapped scope slot without requiring an instance population.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PutTargetOriginalAsync_AFixedScope_StoresItsActualScopeSlotWithoutAnInstancePopulation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", false, false, cancellationToken, mode: "fixed");
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<FixedStoreGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
        await SeedTargetNodesAsync(protection, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var count = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)
            }} WHERE `ScopeSlot` = 1
            """,
            cancellationToken);

        var instances = await ScalarAsync(host, "SELECT COUNT(*) FROM `StoreInstances`", cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, count);
        Assert.Equal(0, instances);
        Assert.DoesNotContain(
            binding.Descriptor.Sources,
            mappedSource => mappedSource.Kind is GraphSourceKind.Instance);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
