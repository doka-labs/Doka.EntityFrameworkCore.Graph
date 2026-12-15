namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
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
            var row = EmptyGenerationRow(descriptor, shape, generation);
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
                    var row = NodeMapRow(descriptor, source, witness, generation, node);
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

    private static Dictionary<string, object> EmptyGenerationRow(
        GraphModelDescriptor descriptor,
        GraphStorageShape shape,
        ulong generation
    )
    {
        var row = ScopeValues(descriptor);
        row.Add("Generation", generation);
        row.Add("ShapeFormat", shape.Format);
        row.Add("ShapeDigest", Convert.FromHexString(shape.DigestHex));
        row.Add("ShapeDocument", Encoding.UTF8.GetBytes(shape.Document));
        row.Add("CoverageValidated", (byte)0);

        return row;
    }

    private static Dictionary<string, object> NodeMapRow(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        GraphAdjacencyEndpointWitnessDescriptor witness,
        ulong generation,
        (Guid Physical, string Name) node
    )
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
                    : node.Name);
        }

        for (var index = 0; index < witness.PrincipalTuple.Count; index++)
        {
            row[witness.WitnessTuple[index].Name] = witness.PrincipalTuple[index].Name switch
            {
                nameof(NodeRow.Graph) => 7L,
                nameof(NodeRow.Tenant) => 11L,
                nameof(NodeRow.Physical) => node.Physical,
                nameof(NodeRow.Name) => node.Name,
                _ => throw new InvalidOperationException("The fixture omitted an actual node witness."),
            };
        }

        return row;
    }
}
