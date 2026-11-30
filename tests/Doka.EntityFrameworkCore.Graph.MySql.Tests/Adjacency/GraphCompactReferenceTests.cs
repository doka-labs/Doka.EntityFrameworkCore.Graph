namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies native compact allocation independently of the later original-edge store.</summary>
public sealed class GraphCompactReferenceTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string IsolateName = "isolate";
    private static readonly string s_originalName = "e" + (char)0x0301 + "dge ";
    private static readonly ScopeKey s_scope = new(2, 11, 7);
    private static readonly Guid s_first = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_isolate = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_original = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphCompactReferenceTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses both actual compact-node layouts for simple and multigraph definitions.</summary>
    public static TheoryData<string, string, bool> NodeLayouts => Cases("nodes", "both");

    /// <summary>Uses both actual compact-original layouts for simple and multigraph definitions.</summary>
    public static TheoryData<string, string, bool> OriginalLayouts => Cases("originals", "both");

    /// <summary>Separates node/original native allocators in simple and multigraph definitions.</summary>
    public static TheoryData<string, bool, bool> GeneratedRoles
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var original in new[] { false, true })
                {
                    cases.Add(target.Alias, original, false);
                    cases.Add(target.Alias, original, true);
                }
            }

            return cases;
        }
    }

    /// <summary>
    /// Distinguishes omitted product allocation from real native NULL under an owned no-auto-zero mode.
    /// </summary>
    public static TheoryData<string, bool, bool, bool> AllocationModes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var original in new[] { false, true })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, original, named, false);
                        cases.Add(target.Alias, original, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Distinguishes a real native collision alone from a subsequent reader/cleanup failure.</summary>
    public static TheoryData<string, bool, bool, bool> ConflictModes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var original in new[] { false, true })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, original, named, false);
                        cases.Add(target.Alias, original, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates node/original roles for a single simple graph shape.</summary>
    public static TheoryData<string, bool> SingleGraphRoles
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Uses named originals in both actual compact-original layouts.</summary>
    public static TheoryData<string, string> NamedOriginalLayouts
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "originals");
                cases.Add(target.Alias, "both");
            }

            return cases;
        }
    }

    private static TheoryData<string, string, bool> Cases(
        params string[] layouts
    )
    {
        var result = new TheoryData<string, string, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var layout in layouts)
            {
                result.Add(target.Alias, layout, false);
                result.Add(target.Alias, layout, true);
            }
        }

        return result;
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task Add_GeneratedNodeMaps_PreserveIsolatesAndReuseTheirUnsignedNativeIdentity(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        List<ulong> generated = [];
        using var observation = database.Probe.Observe();

        // Act
        for (var index = 0; index < batch.Count; index++)
        {
            generated.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    batch[index],
                    cancellationToken));
        }

        var repeated = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            batch[0],
            cancellationToken);

        var inserts = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                "INSERT INTO ",
                StringComparison.Ordinal))
            .ToArray();

        var nodeCount = await CountAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.CompactNode,
            cancellationToken);

        var arcCount = await CountAsync(
            host,
            binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT SUM(`CoverageValidated`) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        var rowCount = batch.Count;
        batch.Dispose();

        // WHY: Release compact source/protection ownership before frame compensation or completion and retained-state
        // checks.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, rowCount);
        Assert.Equal(
            2,
            generated
                .Distinct()
                .Count());

        Assert.All(generated, value => Assert.True(value > 0));
        Assert.Equal(generated[0], repeated);
        Assert.Equal(2L, nodeCount);
        Assert.Equal(0L, arcCount);
        Assert.Equal(0L, coverage);
        Assert.Equal(2, inserts.Length);
        Assert.All(inserts, command => Assert.DoesNotContain("`Node`", command.Sql, StringComparison.Ordinal));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("LAST_INSERT_ID", StringComparison.OrdinalIgnoreCase));

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_OriginalAllocation_RetainsTheCompleteSelectedSparseWitness(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var id = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var repeated = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var stored = await host
            .Set<Dictionary<string, object>>(map.EntityName)
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var selected = binding.Descriptor.Adjacency.Originals.Single(original =>
            original.SourcePaths.Contains(source.Path));

        var other = binding.Descriptor.Adjacency.Originals.Single(original =>
            !original.SourcePaths.Contains(source.Path));

        var inserts = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                "INSERT INTO ",
                StringComparison.Ordinal))
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > 0);
        Assert.Equal(id, repeated);
        Assert.Equal(id, stored["Original"]);
        Assert.Equal(selected.Slot, stored["Source"]);
        var insert = Assert.Single(inserts);
        Assert.DoesNotContain("`Original`", insert.Sql, StringComparison.Ordinal);

        for (var index = 0; index < selected.ScopedPrincipalTuple.Count; index++)
        {
            Assert.Equal(
                root.Value(row, selected.ScopedPrincipalTuple[index].Metadata),
                stored[selected.WitnessTuple[index].Name]);
        }

        Assert.All(other.WitnessTuple, property => Assert.Null(stored[property.Name]));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task BindScope_CompilerDeduplicatedDirectAliases_ShareOneActualNativeNodeMapping(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, aliases: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var sources = binding
            .Descriptor
            .Sources
            .Where(source => source.Kind
                is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        List<ulong> ids = [];
        using var observation = database.Probe.Observe();

        // Act
        foreach (var source in sources)
        {
            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(execution, 8, cancellationToken);
            var row = Assert
                .IsType<MySqlGraphRows<object?[]>>(rows)[0];

            ids.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken));
        }

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
        var inserts = database.Probe.Commands.Count(command => command.Sql.StartsWith(
            "INSERT INTO ",
            StringComparison.Ordinal));

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, sources.Length);
        Assert.Single(
            binding.Descriptor.Adjacency!.Endpoints,
            endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

        Assert.Equal(ids[0], ids[1]);
        Assert.True(ids[0] > 0);
        Assert.Equal(1L, count);
        Assert.Equal(1, inserts);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_ReadOnlyNodeResolution_NeverRepairsAMissingMappingEvenInAnOwnedTarget(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCompactReferences.GetNodeAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken));

        var commands = database.Probe.Commands;
        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_ASeparatelyBoxedScope_CannotLendAnotherRootsInternalProvenance(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

        // WHY: These are real current rows, but this cursor was not lent the protection's operand.
        // Value equality remains valid publicly; this internal scope authority must be borrowed explicitly.
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken));

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_AForeignGeneration_IsRejectedBeforeAnyCompactMapIo(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                999UL,
                source,
                root,
                row,
                cancellationToken));

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_ExistingNodeIds_AreResolvedWithinEachActualRetainedGeneration(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var source = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var first = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            1UL,
            source,
            root,
            row,
            cancellationToken);

        var second = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            2UL,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(first > 0);
        Assert.True(second > 0);
        Assert.NotEqual(first, second);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task ResolveNodeAsync_MissingCovered_IsolateMapsAreReportedAsCorruptionWithoutAutomaticRepair(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        var source = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var nameIndex = source.Key!.Components.Single(component => component.Path[^1] is nameof(NodeKey.Name))
            .Index;

        var map = operation.Binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = host.Model.FindEntityType(map.EntityName)!;
        var nameProperty = metadata.FindProperty("N" + nameIndex.ToString(CultureInfo.InvariantCulture))!;
        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                nameProperty.GetColumnName(
                    StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        // WHY: Corrupt only the isolated mapping; the first/required pair still has healthy maps,
        // allowing the local factory to reach B2's explicit covered-isolate read contract.
        await ExecuteAsync(
            host,
            $$"""
            DELETE FROM {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    GraphAdjacencyTableRole.CompactNode)
            }} WHERE `Generation` = 1 AND {{column}} = @name
            """,
            [new MySqlGraphParameter("name", nameProperty.GetRelationalTypeMapping(), IsolateName, false)],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)
            .Rows
            .Single(row =>
                Equals(root.Value(row, source.Metadata.FindProperty(nameof(NodeRow.Physical))!), s_isolate));

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveNodeAsync(protection, 1UL, source, root, row, cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task BeforeEffect_ARealNewOriginal_IsCorrelatedToTheHeldIdentityInEveryRetainedGeneration(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

        // Act
        protection.BeforeEffect();
        await PutOriginalAsync(host, s_originalName, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        var first = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            1UL,
            source,
            root,
            row,
            cancellationToken);

        var second = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            2UL,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Empty(protection.Originals);
        Assert.True(first > 0);
        Assert.True(second > 0);
        Assert.NotEqual(first, second);
        Assert.Equal(2L, count);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_ARealSameFrameOriginalWithAnUnheldLogicalIdentity_CannotObtainAMap(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        protection.BeforeEffect();
        await PutOriginalAsync(
            host,
            named
                ? "OTHER"
                : s_originalName,
            cancellationToken,
            target: named
                ? FirstName
                : IsolateName);

        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var maps = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        var originals = await host
            .Set<OriginalB>()
            .Where(storedRow => storedRow.Graph == 7)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Contains("held native identity", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(0L, maps);
        Assert.Equal(0, originals);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ActualNativeAllocation_PreservesValuesAboveTheSignedLongRange(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var binding = CreateBinding(host, named);
        var role = Role(original);
        var generated = original
            ? "Original"
            : "Node";

        // WHY: This owned fixture DDL precedes the Host transaction. Product code performs no
        // reseed/DDL, and a native-generated value is read back rather than fabricated in the test.
        await ExecuteAsync(
            host,
            $$"""ALTER TABLE {{Table(host, binding.Descriptor, role)}} AUTO_INCREMENT = 9223372036854775808""",
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var native = await UnsignedAsync(
            host,
            $$"""SELECT `{{generated}}` FROM {{Table(host, binding.Descriptor, role)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > long.MaxValue);
        Assert.Equal(native, id);
        Assert.Equal(9223372036854775808UL, native);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_AnExhaustedNativeAllocator_FailsWithoutWrappingOrReseeding(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var binding = CreateBinding(host, named);
        var role = Role(original);
        await ExecuteAsync(
            host,
            $$"""ALTER TABLE {{Table(host, binding.Descriptor, role)}} AUTO_INCREMENT = 18446744073709551615""",
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var count = await CountAsync(host, binding.Descriptor, role, cancellationToken);

        // Assert
        Assert.Equal(
            MySqlErrorCode.AutoIncrementReadFailed,
            Assert.IsType<MySqlException>(failure)
                .ErrorCode);

        Assert.Equal(0L, count);
        Assert.DoesNotContain(
            commands,
            command =>
                command.Sql.StartsWith("ALTER ", StringComparison.OrdinalIgnoreCase));

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(AllocationModes))]
    public async Task NativeMapValues_NativeNullAndOmittedProductAllocation_WorkUnderNoautovalueonzero(
        string target,
        bool original,
        bool named,
        bool nativeNull
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var role = Role(original);
        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var mode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var changed = IncludeNoAutoValueOnZero(mode);
        var mapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        Exception? failure = null;
        ulong id = 0;
        var productMode = "";
        var afterMode = "";
        NativeCommandObservation[] commands = [];

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, changed, false)],
                cancellationToken);

            productMode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
            using var observation = database.Probe.Observe();

            // Act
            if (nativeNull)
            {
                var values = NativeMapValues(
                    binding.Descriptor,
                    original,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row);

                // WHY: The independent native row includes the generated column with actual NULL.
                // This is not an invented product overload; the product itself always omits that column.
                values[original
                    ? "Original"
                    : "Node"] = null;

                await NativeInsertAsync(host, map, values, cancellationToken);
            }

            id = await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);

            afterMode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
            await frame.CompleteAsync(cancellationToken);

            // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts,
            // failure disposition and zero retained ownership.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.True(id > 0);
        Assert.Contains("NO_AUTO_VALUE_ON_ZERO", productMode, StringComparison.Ordinal);
        Assert.Equal(productMode, afterMode);
        Assert.Equal(mode, restored);
        Assert.Equal(
            nativeNull
                ? 0
                : 1,
            commands.Count(command =>
                command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)));

        Assert.DoesNotContain(
            commands,
            command =>
                command.Sql.Contains("sql_mode", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARealExplicitZeroMap_IsNeverPublishedAsAUsableCompactIdentity(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var generated = original
            ? "Original"
            : "Node";

        var role = Role(original);
        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var mode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var mapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        Exception? failure = null;
        Exception? rejected = null;
        var actualZero = -1L;
        NativeCommandObservation[] commands = [];

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, IncludeNoAutoValueOnZero(mode), false)],
                cancellationToken);

            var values = NativeMapValues(
                binding.Descriptor,
                original,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row);

            values[generated] = 0UL;
            await NativeInsertAsync(host, map, values, cancellationToken);
            actualZero = await ScalarAsync(
                host,
                $$"""SELECT COUNT(*) FROM {{Table(host, binding.Descriptor, role)}} WHERE `{{generated}}` = 0""",
                cancellationToken);

            using var observation = database.Probe.Observe();

            // Act
            rejected = await Record.ExceptionAsync(async () =>
            {
                await ResolveAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken);
            });

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
            await frame.CompensateAsync(rejected!, cancellationToken);

            // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts,
            // failure disposition and zero retained ownership.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, actualZero);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Contains("positive", rejected.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(mode, restored);
        Assert.Same(rejected, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_APrimaryCompactReadCancellation_KeepsItsIdentityBeforeLaterDisposalFailure(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var primary = new OperationCanceledException("The owned compact read was interrupted.", canceled.Token);
        var cleanup = new InvalidOperationException("The owned compact reader cleanup failed after native disposal.");
        var fault = new ReaderFault(primary, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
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

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        // WHY: The interceptor matches the native point-read prefix verbatim; SELECT and FROM share one line.
        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, Role(original))}}
            """;

        fault.Enabled = true;

        var retainedBefore = execution.RetainedRecords;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var observed = failure
            ?? throw new InvalidOperationException("The armed compact-reader fault did not interrupt the point read.");

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(primary);
        var beforeCompensation = facts.PrimaryFailure;
        var nativeStillUsable = await ScalarAsync(host, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(observed, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Same(primary, failure);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Null(beforeCompensation);
        Assert.Null(beforePublisher);
        var secondary = Assert.Single(secondaries);
        Assert.Same(cleanup, secondary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(
            Assert.IsType<FaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(1L, nativeStillUsable);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_HeldOriginalCorrelation_KeepsAReadCancellationBeforeItsDisposalFailure(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var primary = new OperationCanceledException("The owned original correlation was interrupted.", canceled.Token);
        var cleanup = new InvalidOperationException("The actual correlation reader disposal failed after closing.");
        var fault = new ReaderFault(primary, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        protection.BeforeEffect();
        await PutOriginalAsync(host, s_originalName, cancellationToken);
        var source = Source(operation.Binding.Descriptor, original: true);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        fault.ReadPrefix = "SELECT 1 FROM `MapOriginalB`";
        fault.Enabled = true;

        var retainedBefore = execution.RetainedRecords;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                source,
                root,
                row,
                cancellationToken);
        });

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(primary);
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Same(primary, failure);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        var secondary = Assert.Single(secondaries);
        Assert.Same(cleanup, secondary);
        Assert.Null(beforePublisher);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(
            Assert.IsType<FaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ConflictModes))]
    public async Task ResolveAsync_ARealNativeDuplicate_RemainsPrimaryWhenFullRereadOrCleanupCannotComplete(
        string target,
        bool original,
        bool named,
        bool failReread
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var reread = new OperationCanceledException(
            "The current duplicate correlation was interrupted.",
            canceled.Token);

        var cleanup = new InvalidOperationException("The duplicate correlation reader cleanup failed after disposal.");
        var fault = new ReaderFault(reread, cleanup) { OnlyAfterDuplicate = true };
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        var binding = CreateBinding(host, named);
        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        // WHY: This deliberate extra native constraint creates an unrelated REAL1062. The
        // original allocator's full-key re-read must not relabel that conflict as a benign match.
        // Fixture-only DDL precedes the Host transaction and is never a product schema adjustment.
        await ExecuteAsync(
            host,
            $$"""
            ALTER TABLE {{Table(host, binding.Descriptor, role)}} ADD UNIQUE KEY `FaultGeneration`
            (`Generation`)
            """,
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        var wanted = batch[0];

        var parent = await OtherMapValuesAsync(host, protection, source, root, batch, cancellationToken);
        await NativeInsertAsync(host, table, parent, cancellationToken);

        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """;

        fault.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        fault.Enabled = failReread;

        var retainedBefore = execution.RetainedRecords;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                wanted,
                cancellationToken);
        });

        var native = fault.Duplicate;
        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(failure!);
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        var actualNative = Assert.IsType<MySqlException>(native);
        Assert.Same(actualNative, failure);
        Assert.Equal(1062, actualNative.Number);
        Assert.Equal(
            failReread
                ? 2
                : 0,
            secondaries.Length);

        if (failReread)
        {
            Assert.Same(reread, secondaries[0]);
            Assert.Same(cleanup, secondaries[1]);
            Assert.Equal(canceled.Token, reread.CancellationToken);
            Assert.True(
                Assert.IsType<FaultReader>(fault.Reader)
                    .InnerDisposed);
        }

        Assert.Null(beforePublisher);
        Assert.Same(native, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ConflictModes))]
    public async Task ResolveAsync_AFullyCorrelatedRealDuplicate_IsBenignOnlyAfterCleanReaderRelease(
        string target,
        bool original,
        bool named,
        bool cleanupFault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        var cleanup = new InvalidOperationException("A positively correlated duplicate could not close cleanly.");
        var fault = new ReaderFault(
            readFailure: null,
            cleanupFault
                ? cleanup
                : null)
        {
            OnlyAfterDuplicate = true,
            Enabled = cleanupFault,
        };

        await using var host = database.CreateContext(interceptor: fault);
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

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var values = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        fault.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """;

        // WHY: Real native interference inserts the same full tuple immediately before the
        // product INSERT. This creates an actual1062; no synthetic vendor exception is manufactured.
        // WHY: EF awaits this one-shot interceptor callback before the resolve operation and Host scope finish.
        // ReSharper disable once AccessToDisposedClosure
        fault.BeforeInsert = async operationCancellationToken =>
        {
            await NativeInsertAsync(host, table, values, operationCancellationToken);
        };

        var retainedBefore = execution.RetainedRecords;
        ulong id = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            id = await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var native = fault.Duplicate;
        var beforePublisher = native is null
            ? null
            : GraphFailures.Inspect(native);

        var actual = await UnsignedAsync(
            host,
            $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """,
            cancellationToken);

        if (cleanupFault)
        {
            await frame.CompensateAsync(failure!, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        var duplicate = Assert.IsType<MySqlException>(native);
        Assert.Equal(1062, duplicate.Number);
        Assert.True(fault.Injected);
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Null(beforePublisher);

        if (cleanupFault)
        {
            Assert.Same(duplicate, failure);
            var secondary = Assert.Single(secondaries);
            Assert.Same(cleanup, secondary);
            Assert.Same(duplicate, facts.PrimaryFailure);
            Assert.True(
                Assert.IsType<FaultReader>(fault.Reader)
                    .InnerDisposed);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(id > 0);
            Assert.Equal(actual, id);
            Assert.Empty(secondaries);
            Assert.Null(facts.PrimaryFailure);
            Assert.True(facts.CompletionValidated);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ExecuteAsync_GeneratedMaps_KeepTheirCompleteNativePhysicalWitnessForeignKey(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == Role(original));
        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;

        if (original)
        {
            var selected = binding.Descriptor.Adjacency.Originals.Single(candidate =>
                candidate.SourcePaths.Contains(source.Path));

            principal = selected.ScopedPrincipalTuple;
            witness = selected.WitnessTuple;
        }
        else
        {
            var selected = binding.Descriptor.Adjacency.Endpoints.Single(candidate =>
                candidate.Side is GraphAdjacencyEndpointSide.Node);

            principal = selected.PrincipalTuple;
            witness = selected.WitnessTuple;
        }

        var position = principal
            .Select((property, index) => (property, index))
            .Single(pair => pair.property.Name is nameof(NodeRow.Physical))
            .index;

        var property = witness[position].Metadata;
        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                property.GetColumnName(
                    StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            $$"""UPDATE {{Table(host, binding.Descriptor, Role(original))}} SET {{column}} = @missing""",
            [
                new MySqlGraphParameter(
                    "missing",
                    property.GetRelationalTypeMapping(),
                    new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                    false),
            ],
            cancellationToken));

        var native = await UnsignedAsync(
            host,
            $$"""
            SELECT `{{(original ? "Original" : "Node")}}`
            FROM {{Table(host, binding.Descriptor, Role(original))}}
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            1452,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(id, native);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ExecuteAsync_ASparseSourceSelector_CannotSubstituteForTheOtherFullOriginalWitness(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original: true);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        var id = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var other = binding.Descriptor.Adjacency!.Originals.Single(candidate =>
            !candidate.SourcePaths.Contains(source.Path));

        var role = binding.Descriptor.Adjacency.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("Source")!.GetRelationalTypeMapping();

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
            }} SET `Source` = @other
            """,
            [new MySqlGraphParameter("other", mapping, other.Slot, false)],
            cancellationToken));

        var native = await UnsignedAsync(
            host,
            $$"""SELECT `Original` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? 4025
                : 3819,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(id, native);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task
        ResolveOriginalAsync_MissingMapsOfAnExistingOriginal_AreNotSilentlyRecreatedUnderCoveredGenerations(
            string target,
            string layout,
            bool named
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);

        // WHY: This deliberate uncoordinated Host insertion corrupts prior complete coverage.
        // A local graph request must detect the missing existing-original map, not implicitly rebuild it.
        await PutOriginalAsync(host, s_originalName, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var existing = Assert.Single(protection.Originals);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                existing.Source,
                existing.Root,
                existing.Values,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARolledBackMappingHandle_StaysRevokedWhenAFreshTargetReissuesTheGeneration(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var source = Source(binding.Descriptor, original);
        var firstExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var firstFacts = new MySqlGraphMutationBoundary();
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        using var old = await MySqlGraphWriteProtection.BootstrapAsync(firstFrame, binding, s_scope, cancellationToken);
        using var firstRoot = MySqlGraphWriterSourceQuery.BindScope(
            firstFrame,
            source,
            old.GraphKey,
            MySqlGraphWriterLock.Share);

        using var firstRows = await firstRoot.ReadAsync(firstExecution, 8, cancellationToken);
        var firstRow = Assert
            .IsType<MySqlGraphRows<object?[]>>(firstRows)[0];

        var oldGeneration = old.GenerationState.TargetGeneration!.Value;
        await ResolveAsync(old, oldGeneration, source, firstRoot, firstRow, cancellationToken);
        var primary = new InvalidOperationException("The unvalidated target was abandoned.");
        await firstFrame.CompensateAsync(primary, cancellationToken);
        var reconciliation = old.ReconcileRollback();

        // WHY: Release the rolled-back compact authority and views before opening a fresh generation to test stale
        // authority rejection.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        firstRows.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        firstRoot.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        old.Dispose();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var fresh = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            fresh.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var rejected = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(old, oldGeneration, source, firstRoot, firstRow, cancellationToken);
        });

        var staleCommands = database.Probe.Commands;
        var id = await ResolveAsync(
            fresh,
            fresh.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(rejected, exactMatch: false);
        Assert.Empty(staleCommands);
        Assert.Equal(oldGeneration, fresh.GenerationState.TargetGeneration);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, reconciliation);
        Assert.True(id > 0);
        Assert.Equal(1L, count);
        Assert.Equal(0L, firstExecution.RetainedRecords);
        Assert.Same(primary, firstFacts.PrimaryFailure);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ABoundedRetainedStateFailure_ReleasesOnlyActualOwnedRecordsWithoutMapEffects(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        var row = batch[0];

        // WHY: Exhaust the map operation after genuine setup, independently of metadata's own footprint.
        var reservation = execution.RemainingRetainedRecords!.Value;
        execution.Retain(reservation);
        var before = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var after = execution.RetainedRecords;
        var commands = database.Probe.Commands;
        execution.Release(reservation);
        batch.Dispose();

        // WHY: Release compact source/protection ownership before frame compensation or completion and retained-state
        // checks.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(before, after);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SingleGraphRoles))]
    public async Task ResolveAsync_RequestedCompactionElidedForNativeNarrowAnchors_NeverAllocatesAPrivateMap(
        string target,
        bool original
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
                    .ToTables("Narrow_")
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
            new NativeEdge
            {
                StorageId = 31,
                GraphId = 7,
                FromId = 21,
                ToId = 21,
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
        var source = binding.Descriptor.Sources.Single(source => source.Kind
            == (original
                ? GraphSourceKind.Edge
                : GraphSourceKind.Node));

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            binding.Descriptor.Adjacency!.Tables,
            table =>
                table.Role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal);

        Assert.Empty(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SingleGraphRoles))]
    public async Task ResolveAsync_AFixedUnmappedScope_UsesItsNativeScopeSlotWithoutRequiringAnInstanceRow(
        string target,
        bool original
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureFixed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NodeRow
            {
                Graph = 7,
                Tenant = 11,
                Physical = s_first,
                Name = FirstName,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NodeRow
            {
                Graph = 8,
                Tenant = 11,
                Physical = s_first,
                Name = "outside",
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new OriginalB
            {
                Graph = 7,
                Tenant = 11,
                Physical = s_original,
                Name = s_originalName,
                From = FirstName,
                To = FirstName,
                Enabled = true,
            },
            cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<FixedMapGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var slot = await ScalarAsync(
            host,
            $$"""SELECT `ScopeSlot` FROM {{Table(host, binding.Descriptor, Role(original))}}""",
            cancellationToken);

        var instances = await host
            .Set<InstanceRow>()
            .CountAsync(cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > 0);
        Assert.Equal(1L, slot);
        Assert.Equal(0, instances);
        Assert.DoesNotContain(binding.Descriptor.Sources, candidate => candidate.Kind is GraphSourceKind.Instance);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task GetNodeAsync_NativeCollationAliases_ResolveTheSameExistingNodeIdWithoutReallocation(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original: false);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var original = await MySqlGraphCompactReferences.ResolveNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactNode);

        var index = source.Key!.Components.Single(component => component.Path[^1] is nameof(NodeKey.Name))
            .Index;

        var property = host.Model.FindEntityType(map.EntityName)!
            .FindProperty("N" + index.ToString(CultureInfo.InvariantCulture))!;

        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                property.GetColumnName(
                    StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
            }} SET {{column}} = @alias
            """,
            [new MySqlGraphParameter("alias", property.GetRelationalTypeMapping(), "RESUME", false)],
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var id = await MySqlGraphCompactReferences.GetNodeAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        var alias = await StringAsync(
            host,
            $$"""SELECT {{column}} FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)}}""",
            cancellationToken);

        var collation = await StringAsync(
            host,
            """
            SELECT COLLATION_NAME FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'MapNodes' AND COLUMN_NAME = 'Name'
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(original, id);
        Assert.Equal("RESUME", alias);
        Assert.NotEqual(FirstName, alias);
        Assert.Equal("utf8mb4_unicode_ci", collation);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NodeLayouts))]
    public async Task BindScope_LiteralNodeFamiliesWithOnePhysicalRow_KeepDistinctFullCanonicalMaps(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, families: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var sources = binding
            .Descriptor
            .Sources
            .Where(candidate => candidate.Kind
                is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        List<ulong> ids = [];
        List<object?> physical = [];

        // Act
        foreach (var source in sources)
        {
            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(execution, 8, cancellationToken);
            var row = Assert
                .IsType<MySqlGraphRows<object?[]>>(rows)[0];

            physical.Add(root.Value(row, source.Metadata.FindProperty(nameof(NodeRow.Physical))!));
            ids.Add(
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken));
        }

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(2, sources.Length);
        Assert.Equal(physical[0], physical[1]);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.All(ids, id => Assert.True(id > 0));
        Assert.Equal(2L, count);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARoot_CannotLendItsValuesUnderAnotherDeclaredSourceDescriptor(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        var otherSource = Source(binding.Descriptor, !original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                otherSource,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_DisposedActualRoots_AreRejectedBeforeMapIoEvenWhileTheirOwnedBatchIsAlive(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        // WHY: Revoke the compact source root before asserting the original-coordinate resolution fails without
        // native dispatch.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARealCurrentBatchOfAnotherFrameAndScope_CannotBorrowThisProtection(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);

        // WHY: Exercise foreign-frame ownership with independent live data. Sharing the physical
        // tables would turn this invariant test into a dependency on bootstrap's lock footprint.
        await using var otherDatabase = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await using var otherHost = otherDatabase.CreateContext();
        await OpenAsync(host, cancellationToken);
        await OpenAsync(otherHost, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var otherTransaction = await otherHost.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var otherBinding = CreateBinding(otherHost, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var otherExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var otherFacts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherFacts,
            cancellationToken);

        var source = Source(binding.Descriptor, original);
        var otherSource = Source(otherBinding.Descriptor, original);
        using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
            otherFrame,
            otherSource,
            GraphInstanceKey.Of(new ScopeKey(2, 11, 8)),
            MySqlGraphWriterLock.Share);

        using var otherRows = await otherRoot.ReadAsync(otherExecution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(otherRows)[0];

        // WHY: Establish the foreign witness before this scope's barrier; the ownership test
        // must not depend on incidental neighboring InnoDB range-lock footprints during setup.
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                otherRoot,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await otherFrame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await otherFrame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(otherFacts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NamedOriginalLayouts))]
    public async Task ResolveOriginalAsync_ANativeLogicalOriginalAlias_ReusesTheCompleteScopedMapWithoutRewritingIt(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named: true);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original: true);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        var first = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var index = source.Key!.Components.Single(component => component.Path[^1] is nameof(OriginalKey.Name))
            .Index;

        var property = host.Model.FindEntityType(map.EntityName)!
            .FindProperty("L" + index.ToString(CultureInfo.InvariantCulture))!;

        var column = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                property.GetColumnName(
                    StoreObjectIdentifier.Table(map.TableName, map.Schema))!);

        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
            }} SET {{column}} = @alias
            """,
            [new MySqlGraphParameter("alias", property.GetRelationalTypeMapping(), "EDGE", false)],
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var repeated = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var commands = database.Probe.Commands;
        var actual = await StringAsync(
            host,
            $$"""SELECT {{column}} FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(first, repeated);
        Assert.Equal("EDGE", actual);
        Assert.NotEqual(s_originalName, actual);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_NativeAllocatorInterference_IsCorrelatedByFullIdentityInsteadOfExpectedSequence(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        var interference = new ReaderFault(readFailure: null, cleanupFailure: null);
        await using var host = database.CreateContext(interceptor: interference);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        var row = batch[0];
        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var otherValues = await OtherMapValuesAsync(host, protection, source, root, batch, cancellationToken);
        var wantedValues = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        interference.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        interference.BeforeInsert = async operationCancellationToken =>
        {
            // WHY: EF awaits this one-shot interceptor callback before the resolve operation and Host scope finish.
            // ReSharper disable once AccessToDisposedClosure
            await NativeInsertAsync(host, table, otherValues, operationCancellationToken);
        };

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, role, cancellationToken);
        var native = await NativeIdentityAsync(
            host,
            table,
            wantedValues,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        var other = await NativeIdentityAsync(
            host,
            table,
            otherValues,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(interference.Injected);
        Assert.Null(interference.Duplicate);
        Assert.Equal(2L, count);
        Assert.NotEqual(other, id);
        Assert.Equal(native, id);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_TheSameCanonicalValuesInAnotherRealScope_NeverSupplyThisScopesCompactId(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        ulong otherId;
        ulong otherGeneration;
        var otherBinding = CreateBinding(host, named, new ScopeKey(2, 11, 8));

        await using (var otherTransaction = await host.Database.BeginTransactionAsync(cancellationToken))
        {
            var otherExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var otherFacts = new MySqlGraphMutationBoundary();
            await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
                otherBinding,
                otherExecution,
                otherFacts,
                cancellationToken);

            using var otherProtection = await MySqlGraphWriteProtection.BootstrapAsync(
                otherFrame,
                otherBinding,
                new ScopeKey(2, 11, 8),
                cancellationToken);

            var otherSource = Source(otherBinding.Descriptor, original);
            using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
                otherFrame,
                otherSource,
                otherProtection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var otherRows = await otherRoot.ReadAsync(otherExecution, 8, cancellationToken);
            otherGeneration = otherProtection.GenerationState.TargetGeneration!.Value;
            otherId = await ResolveAsync(
                otherProtection,
                otherGeneration,
                otherSource,
                otherRoot,
                Assert
                    .IsType<MySqlGraphRows<object?[]>>(otherRows)[0],
                cancellationToken);

            await otherFrame.CompleteAsync(cancellationToken);

            // WHY: Close the other Graph frame before explicitly committing its unrelated unvalidated target for the
            // contamination control.
            // ReSharper disable once DisposeOnUsingVariable
            await otherFrame.DisposeAsync();

            // WHY: This is an explicit fixture Host commit of an unvalidated target, not a Graph
            // coverage/rebuild receipt. Its unrelated in-progress scope must not authorize this one.
            await otherTransaction.CommitAsync(cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == Role(original));
        var expected = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var native = await NativeIdentityAsync(
            host,
            table,
            expected,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(otherGeneration, protection.GenerationState.TargetGeneration);
        Assert.True(otherId > 0);
        Assert.True(id > 0);
        Assert.NotEqual(otherId, id);
        Assert.Equal(native, id);
        Assert.Equal(2L, count);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        CancellationToken cancellationToken,
        bool aliases = false,
        bool originalPresent = true,
        bool families = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout, named, aliases, families),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();

            foreach (var graph in new[] { 7L, 8L })
            {
                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new InstanceRow
                    {
                        Graph = graph,
                        Tenant = 11,
                    },
                    cancellationToken);

                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new NodeRow
                    {
                        Graph = graph,
                        Tenant = 11,
                        Physical = s_first,
                        Name = FirstName,
                        Enabled = true,
                    },
                    cancellationToken);

                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new NodeRow
                    {
                        Graph = graph,
                        Tenant = 11,
                        Physical = s_isolate,
                        Name = IsolateName,
                        Enabled = true,
                    },
                    cancellationToken);

                if (originalPresent)
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        seed,
                        new OriginalB
                        {
                            Graph = graph,
                            Tenant = 11,
                            Physical = s_original,
                            Name = s_originalName,
                            From = FirstName,
                            To = FirstName,
                            Enabled = true,
                        },
                        cancellationToken);
                }
            }

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static PlannedOperation Local(
        NativeContext host,
        bool named
    )
    {
        var node = new NodeKey(3, "RESUME");
        var structure = new EdgeInput<NodeKey>(node, node);

        if (named)
        {
            var binding = host
                .Graph<NamedMapGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var request = new GraphEdgeAddRequest<ScopeKey, NodeKey, OriginalKey>(
                binding,
                new OriginalKey(5, "EDGE"),
                structure,
                default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simple = host
            .Graph<SimpleMapGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var operation = new GraphEdgeAddRequest<ScopeKey, NodeKey, SimpleEdgeKey<NodeKey>>(
            simple,
            new SimpleEdgeKey<NodeKey>(node, node, EdgeKind.Undirected),
            structure,
            default);

        return new PlannedOperation(
            simple.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, operation, cancellationToken));
    }

    /// <summary>
    /// Builds an independent known empty relation with two isolated nodes and two retained generations.
    /// </summary>
    private static async Task SeedCoveredEmptyAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        var adjacency = descriptor.Adjacency!;
        var shape = descriptor.StorageShape!;
        var headerRole = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Scope);
        var generationRole = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Generation);
        var header = ScopeValues(descriptor);
        header.Add("NextGeneration", 3UL);
        await NativeDatabase.InsertMappedFixtureRowAsync(host, headerRole.EntityName, header, cancellationToken);

        foreach (var generation in new[] { 1UL, 2UL })
        {
            var row = ScopeValues(descriptor);
            row.Add("Generation", generation);
            row.Add("ShapeFormat", shape.Format);
            row.Add("ShapeDigest", Convert.FromHexString(shape.DigestHex));
            row.Add("ShapeDocument", Encoding.UTF8.GetBytes(shape.Document));
            row.Add("CoverageValidated", (byte)0);
            await NativeDatabase.InsertMappedFixtureRowAsync(host, generationRole.EntityName, row, cancellationToken);
        }

        var nodeMap = adjacency.Tables.SingleOrDefault(table => table.Role is GraphAdjacencyTableRole.CompactNode);

        if (nodeMap is not null)
        {
            var source = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
            var witness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

            foreach (var generation in new[] { 1UL, 2UL })
            {
                foreach (var node in new[] { (s_first, FirstName), (s_isolate, IsolateName) })
                {
                    var row = ScopeValues(descriptor);
                    row.Add("Generation", generation);

                    var indexedComponents = source.Key!.Components;

                    // WHY: Populate native key columns in the declared component order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
                    {
                        var component = indexedComponents[componentIndex];
                        row.Add(
                            "N" + component.Index.ToString(CultureInfo.InvariantCulture),
                            component.Path[^1] is nameof(NodeKey.Kind)
                                ? (byte)3
                                : node.Item2);
                    }

                    for (var index = 0; index < witness.PrincipalTuple.Count; index++)
                    {
                        row[witness.WitnessTuple[index].Name] = witness.PrincipalTuple[index].Name switch
                        {
                            nameof(NodeRow.Graph) => 7L,
                            nameof(NodeRow.Tenant) => 11L,
                            nameof(NodeRow.Physical) => node.Item1,
                            nameof(NodeRow.Name) => node.Item2,
                            _ => throw new InvalidOperationException("The fixture omitted an actual node witness."),
                        };
                    }

                    await NativeDatabase.InsertMappedFixtureRowAsync(host, nodeMap.EntityName, row, cancellationToken);
                }
            }
        }

        var originals = await host
                .Set<OriginalA>()
                .Where(row => row.Graph == 7)
                .CountAsync(cancellationToken)
            + await host
                .Set<OriginalB>()
                .Where(row => row.Graph == 7)
                .CountAsync(cancellationToken);

        var arcs = await CountAsync(
            host,
            descriptor,
            descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        if (originals != 0
            || arcs != 0
            || (nodeMap is not null
                && await CountAsync(host, descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken) != 4))
        {
            throw new InvalidOperationException(
                "The explicit isolated-node fixture is not its known complete relation.");
        }

        // WHY: Coverage is a referenced key. The independently seeded known-empty population
        // is activated only after its complete source and private-row counts have been checked.
        await ExecuteAsync(
            host,
            $$"""UPDATE {{Table(host, descriptor, GraphAdjacencyTableRole.Generation)}} SET `CoverageValidated` = 1""",
            [],
            cancellationToken);

        var mapping = host.Model.FindEntityType(headerRole.EntityName)!.FindProperty("ActiveShape")!
            .GetRelationalTypeMapping();

        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{Table(host, descriptor, GraphAdjacencyTableRole.Scope)}}
            SET `ActiveGeneration` = 2, `ActiveShape` = @shape, `ActiveProof` = 1
            """,
            [new MySqlGraphParameter("shape", mapping, Convert.FromHexString(shape.DigestHex), false)],
            cancellationToken);
    }

    private static Dictionary<string, object> ScopeValues(
        GraphModelDescriptor descriptor
    )
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var key = descriptor.Sources.First(source => source.GraphKey is not null)
            .GraphKey!;

        var indexedComponents = key.Components;

        // WHY: Populate native scope columns in the declared component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            values.Add(
                "S" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(ScopeKey.Domain) => (object)(byte)2,
                    nameof(ScopeKey.Tenant) => 11L,
                    nameof(ScopeKey.Graph) => 7L,
                    _ => throw new InvalidOperationException("The fixture omitted a complete actual scope coordinate."),
                });
        }

        return values;
    }

    /// <summary>Executes independent native setup using actual mappings and delimited identifiers.</summary>
    private static async Task<int> ExecuteAsync(
        NativeContext host,
        string sql,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        // WHY: Bind native setup parameters in the supplied list order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < parameters.Count; index++)
        {
            var value = parameters[index];
            command.Parameters.Add(value.Mapping.CreateParameter(command, value.Name, value.Value, value.IsNullable));
        }

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Task<int> PutOriginalAsync(
        NativeContext host,
        string name,
        CancellationToken cancellationToken,
        string? target = null
    )
    {
        var entity = host.Model.FindEntityType(typeof(OriginalB))!;
        var guid = entity.FindProperty(nameof(OriginalB.Physical))!.GetRelationalTypeMapping();
        var text = entity.FindProperty(nameof(OriginalB.Name))!.GetRelationalTypeMapping();

        return ExecuteAsync(
            host,
            """
            INSERT INTO `MapOriginalB` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`)
            VALUES (7,11,@physical,@name,@from,@to,1)
            """,
            [
                new MySqlGraphParameter("physical", guid, s_original, false),
                new MySqlGraphParameter("name", text, name, false),
                new MySqlGraphParameter("from", text, FirstName, false),
                new MySqlGraphParameter("to", text, target ?? FirstName, false),
            ],
            cancellationToken);
    }

    private static ValueTask<ulong> ResolveAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => source.Kind is GraphSourceKind.Edge
        ? MySqlGraphCompactReferences.ResolveOriginalAsync(protection, generation, source, root, row, cancellationToken)
        : MySqlGraphCompactReferences.ResolveNodeAsync(protection, generation, source, root, row, cancellationToken);

    private static GraphSourceDescriptor Source(
        GraphModelDescriptor descriptor,
        bool original
    ) => descriptor.Sources.Single(source => original
        ? source.Metadata.ClrType == typeof(OriginalB)
        : source.Kind is GraphSourceKind.HostNode);

    private static GraphAdjacencyTableRole Role(
        bool original
    ) => original
        ? GraphAdjacencyTableRole.CompactOriginal
        : GraphAdjacencyTableRole.CompactNode;

    private static string IncludeNoAutoValueOnZero(
        string mode
    )
    {
        if (mode
            .Split(',')
            .Contains("NO_AUTO_VALUE_ON_ZERO", StringComparer.Ordinal))
        {
            return mode;
        }

        return mode.Length is 0
            ? "NO_AUTO_VALUE_ON_ZERO"
            : mode + ",NO_AUTO_VALUE_ON_ZERO";
    }

    private static async Task<string> StringAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<ulong> UnsignedAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return reader.GetFieldValue<ulong>(0);
    }

    /// <summary>
    /// Builds an explicit independent native NULL/zero fixture row, not a product allocation decoder.
    /// </summary>
    private static Dictionary<string, object?> NativeMapValues(
        GraphModelDescriptor descriptor,
        bool original,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var values = ScopeValues(descriptor)
            .ToDictionary(
                pair => pair.Key,
                pair => (object?)pair.Value,
                StringComparer.Ordinal);

        values.Add("Generation", generation);
        var key = source.Key!;

        if (!original
            || descriptor.IsMultigraph)
        {
            var prefix = original
                ? "L"
                : "N";

            var parts = root.Components(key, row);

            for (var index = 0; index < parts.Length; index++)
            {
                values.Add(prefix + index.ToString(CultureInfo.InvariantCulture), parts[index]);
            }
        }

        IReadOnlyList<GraphPropertyDescriptor> principal;
        IReadOnlyList<GraphPropertyDescriptor> witness;

        if (original)
        {
            var bound = descriptor.Adjacency!.Originals.Single(candidate =>
                candidate.SourcePaths.Contains(source.Path));

            values.Add("Source", bound.Slot);
            principal = bound.ScopedPrincipalTuple;
            witness = bound.WitnessTuple;
        }
        else
        {
            var bound = descriptor.Adjacency!.Endpoints.Single(candidate =>
                candidate.Side is GraphAdjacencyEndpointSide.Node);

            principal = bound.PrincipalTuple;
            witness = bound.WitnessTuple;
        }

        for (var index = 0; index < principal.Count; index++)
        {
            values[witness[index].Name] = root.Value(row, principal[index].Metadata);
        }

        return values;
    }

    private static Task<int> NativeInsertAsync(
        NativeContext host,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object?> values,
        CancellationToken cancellationToken
    )
    {
        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var sql = host.GetService<ISqlGenerationHelper>();
        List<string> columns = [];
        List<string> slots = [];
        List<MySqlGraphParameter> parameters = [];

        foreach (var property in metadata.GetProperties())
        {
            var name = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            var value = values.GetValueOrDefault(property.Name);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    value is null || property.IsNullable));

            columns.Add(sql.DelimitIdentifier(property.GetColumnName(store)!));
            slots.Add($$"""@{{name}}""");
        }

        return ExecuteAsync(
            host,
            $$"""
            INSERT INTO {{sql.DelimitIdentifier(table.TableName, table.Schema)}}
            ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """,
            parameters,
            cancellationToken);
    }

    /// <summary>
    /// Builds another real parent/map tuple for independent native interference and conflict controls.
    /// </summary>
    private static async Task<Dictionary<string, object?>> OtherMapValuesAsync(
        NativeContext host,
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        if (source.Kind is not GraphSourceKind.Edge)
        {
            return NativeMapValues(
                protection.Descriptor,
                original: false,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                rows[1]);
        }

        var metadata = host.Model.FindEntityType(typeof(OriginalA))!;
        var mapping = metadata.FindProperty(nameof(OriginalA.Physical))!.GetRelationalTypeMapping();
        await ExecuteAsync(
            host,
            """
            INSERT INTO `MapOriginalA` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`)
            VALUES (7,11,@id,'other','isolate','isolate',1)
            """,
            [new MySqlGraphParameter("id", mapping, new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), false)],
            cancellationToken);

        var otherSource = protection.Descriptor.Sources.Single(candidate =>
            candidate.Metadata.ClrType == typeof(OriginalA));

        using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
            protection.Frame,
            otherSource,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var otherRows = await otherRoot.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(otherRows)
                .Rows);

        return NativeMapValues(
            protection.Descriptor,
            original: true,
            protection.GenerationState.TargetGeneration!.Value,
            otherSource,
            otherRoot,
            row);
    }

    /// <summary>Reads an expected native identity through the complete independently bound fixture tuple.</summary>
    private static async Task<ulong> NativeIdentityAsync(
        NativeContext host,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object?> expected,
        string generated,
        CancellationToken cancellationToken
    )
    {
        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        List<string> predicates = [];

        foreach (var (propertyName, value) in expected)
        {
            var property = metadata.FindProperty(propertyName)!;
            var name = "key" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        value,
                        value is null || property.IsNullable));

            predicates.Add($$"""{{sql.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        command.CommandText = $$"""
            SELECT {{
                sql.DelimitIdentifier(metadata.FindProperty(generated)!.GetColumnName(store)!)
            }} FROM {{sql.DelimitIdentifier(table.TableName, table.Schema)}}
            WHERE {{string.Join(" AND ", predicates)}}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var result = reader.GetFieldValue<ulong>(0);

        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The independent complete native map tuple was not unique.");
        }

        return result;
    }

    private static GraphBinding CreateBinding(
        NativeContext host,
        bool named,
        ScopeKey? scope = null
    ) => named
        ? host
            .Graph<NamedMapGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding
        : host
            .Graph<SimpleMapGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding;

    private static async Task OpenAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
    }

    private static string Table(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        return context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }

    private static Task<long> CountAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        $$"""SELECT COUNT(*) FROM {{Table(context, descriptor, role)}}""",
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool aliases,
        bool families = false
    )
    {
        model
            .Entity<InstanceRow>()
            .ToTable("MapInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model
            .Entity<NodeRow>()
            .ToTable("MapNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Physical,
        });

        node
            .Property(row => row.Physical)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        OriginalMapping<OriginalA>(model, "MapOriginalA");
        OriginalMapping<OriginalB>(model, "MapOriginalB");
        var scope = GraphKey.Components(
            (ScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new ScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        var originalKey = GraphKey.Components(
            (OriginalKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new OriginalKey(parts.Kind, parts.Name));

        if (named)
        {
            model.HasGraph<NamedMapGraph>(Definition);
        }
        else
        {
            model.HasGraph<SimpleMapGraph>(Definition);
        }

        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<InstanceRow>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    Domain = (byte)2,
                    row.Tenant,
                    row.Graph,
                }));

            graph.HostNodes<NodeRow>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled));

            if (families)
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)4,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }
            else if (aliases)
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<OriginalA>(source =>
            {
                source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.From,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.To,
                        })
                    .WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        originalKey,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Edges<OriginalB>(source =>
            {
                source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.From,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.To,
                        })
                    .WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        originalKey,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Adjacency(storage =>
            {
                storage.ToTables("MapAdj_");

                if (layout is "nodes" or "both")
                {
                    storage.CompactNodeReferences();
                }

                if (layout is "originals" or "both")
                {
                    storage.CompactOriginalReferences();
                }
            });
        }
    }

    private static void ConfigureFixed(
        ModelBuilder model
    )
    {
        Configure(model, "both", named: false, aliases: false);
        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        model.HasGraph<FixedMapGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges()
                .FixedInstance(7L);

            graph.HostNodes<NodeRow>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalA>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalB>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Adjacency(storage => storage
                .ToTables("FixedAdj_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void OriginalMapping<TEntity>(
        ModelBuilder model,
        string table
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(table)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "Physical");
        entity.HasIndex("Graph", "Tenant", "Name");
        entity
            .Property<Guid>("Physical")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<string>("Name")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("From")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("To")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    /// <summary>Faults a real selected reader and observes the unchanged native duplicate object.</summary>
    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly Exception? _cleanupFailure;
        private readonly Exception? _readFailure;

        public ReaderFault(
            Exception? readFailure,
            Exception? cleanupFailure
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal string ReadPrefix { get; set; } = "unarmed";
        internal string InsertPrefix { get; set; } = "unarmed";
        internal bool Enabled { get; set; }
        internal bool OnlyAfterDuplicate { get; init; }
        internal Func<CancellationToken, Task>? BeforeInsert { get; set; }
        internal bool Injected { get; private set; }
        internal MySqlException? Duplicate { get; private set; }
        internal FaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Injected
                && BeforeInsert is { } inject
                && command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal))
            {
                Injected = true;
                await inject(cancellationToken);
            }

            return result;
        }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                && eventData.Exception is MySqlException { Number: 1062 } duplicate)
            {
                Duplicate = duplicate;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && Reader is null
                && (!OnlyAfterDuplicate || Duplicate is not null)
                && command.CommandText.StartsWith(ReadPrefix, StringComparison.Ordinal))
            {
                Reader = new FaultReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Injects independent read/disposal faults while actually releasing the underlying native reader.
    /// </summary>
    private sealed class FaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception? _cleanupFailure;
        private readonly Exception? _readFailure;

        public FaultReader(
            DbDataReader inner,
            Exception? readFailure,
            Exception? cleanupFailure
        )
            : base(inner)
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal bool InnerDisposed { get; private set; }
        public override int Depth => Inner.Depth;
        public override int FieldCount => Inner.FieldCount;
        public override bool HasRows => Inner.HasRows;
        public override bool IsClosed => Inner.IsClosed;
        public override int RecordsAffected => Inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => Inner[ordinal];

        public override object this[
            string name
        ] => Inner[name];

        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        public override bool NextResult() => Inner.NextResult();

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => Inner.NextResultAsync(cancellationToken);

        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();
        protected override void CloseReader() => Inner.Close();
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => _readFailure is null
            ? Inner.Read()
            : throw _readFailure;

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => _readFailure is null
            ? Inner.ReadAsync(cancellationToken)
            : Task.FromException<bool>(_readFailure);

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            // WHY: The cleanup failure must be real to the consumer without leaking the actual
            // server reader. Subsequent native commands independently verify it has been released.
            await Inner.DisposeAsync();
            InnerDisposed = true;

            if (_cleanupFailure is not null)
            {
                throw _cleanupFailure;
            }
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                Inner.Dispose();
                InnerDisposed = true;

                if (_cleanupFailure is not null)
                {
                    throw _cleanupFailure;
                }
            }
        }
    }

    /// <summary>Preserves literal and mapped graph-scope components.</summary>
    public readonly record struct ScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Preserves literal selection and native string identity.</summary>
    public readonly record struct NodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Preserves the complete multigraph logical owner.</summary>
    public readonly record struct OriginalKey(
        byte Kind,
        string Name
    );

    /// <summary>Declares a simple graph with no extra host inheritance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleMapGraph : GraphAccess<ScopeKey, NodeKey>;

    /// <summary>Declares independently named original edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedMapGraph : GraphAccess<ScopeKey, NodeKey, OriginalKey>;

    /// <summary>Declares an explicit fixed instance without a Host instance mapping.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedMapGraph : GraphAccess<long, NodeKey>;

    /// <summary>Supplies the real host graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InstanceRow
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; set; }
    }

    /// <summary>Supplies real mapped nodes, including an isolate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeRow : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets native canonical string identity.</summary>
        public string Name { get; set; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the first independent physical original population.</summary>
    public sealed class OriginalA : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; init; }

        /// <summary>Gets or sets logical original identity.</summary>
        public string Name { get; init; } = "";

        /// <summary>Gets or sets the source component.</summary>
        public string From { get; init; } = "";

        /// <summary>Gets or sets the target component.</summary>
        public string To { get; init; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; init; }
    }

    /// <summary>Supplies the second independent physical original population.</summary>
    public sealed class OriginalB : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; init; }

        /// <summary>Gets or sets logical original identity.</summary>
        public string Name { get; init; } = "";

        /// <summary>Gets or sets the source component.</summary>
        public string From { get; init; } = "";

        /// <summary>Gets or sets the target component.</summary>
        public string To { get; init; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; init; }
    }
}
