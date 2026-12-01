namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    private static PlannedOperation Local(
        NativeContext host,
        bool named,
        bool remove,
        EdgeKind kind = EdgeKind.Undirected
    )
    {
        var from = new NodeKey(
            3,
            kind is EdgeKind.Directed
                ? "RESUME"
                : SecondName);

        var to = new NodeKey(
            3,
            kind is EdgeKind.Directed
                ? SecondName
                : "RESUME");

        var structure = new EdgeInput<NodeKey>(from, to);

        if (named)
        {
            var binding = host
                .Graph<NamedStoreGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var key = new OriginalKey(5, "EDGE");

            if (remove)
            {
                var request = new GraphEdgeRemoveRequest<ScopeKey, NodeKey, OriginalKey>(binding, key, default);

                return new PlannedOperation(
                    binding.HostBinding,
                    (frame, cancellationToken) =>
                        MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
            }

            var add = new GraphEdgeAddRequest<ScopeKey, NodeKey, OriginalKey>(binding, key, structure, default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, add, cancellationToken));
        }

        var simple = host
            .Graph<SimpleStoreGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var identity = new SimpleEdgeKey<NodeKey>(from, to, kind);

        if (remove)
        {
            var request = new GraphEdgeRemoveRequest<ScopeKey, NodeKey, SimpleEdgeKey<NodeKey>>(
                simple,
                identity,
                default);

            return new PlannedOperation(
                simple.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var operation = new GraphEdgeAddRequest<ScopeKey, NodeKey, SimpleEdgeKey<NodeKey>>(
            simple,
            identity,
            structure,
            default);

        return new PlannedOperation(
            simple.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, operation, cancellationToken));
    }

    /// <summary>Sets up a known relation; this fixture transition is not a rebuild/coverage implementation.</summary>
    private static async Task SeedCoveredAsync(
        NativeContext host,
        GraphBinding binding,
        CancellationToken cancellationToken,
        ScopeKey? scope = null,
        bool includeNodeFamilies = false
    )
    {
        var graph = scope ?? s_scope;

        for (var generationIndex = 0; generationIndex < 2; generationIndex++)
        {
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                facts,
                cancellationToken);

            using var protection = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                graph,
                cancellationToken);

            await SeedTargetNodesAsync(protection, cancellationToken);

            if (includeNodeFamilies)
            {
                await SeedTargetNodeFamiliesAsync(protection, cancellationToken);
            }

            // WHY: Seed each declared edge source in descriptor order before qualifying coverage.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (source.Kind is not GraphSourceKind.Edge)
                {
                    continue;
                }

                using var root = MySqlGraphWriterSourceQuery.BindScope(
                    frame,
                    source,
                    protection.GraphKey,
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 2, cancellationToken);

                if (rows is null)
                {
                    continue;
                }

                for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
                        protection,
                        source,
                        root,
                        rows[rowIndex],
                        cancellationToken);
                }
            }

            var generation = FixtureTarget(protection);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the completed producer frame before independent native corruption/setup SQL and subsequent
            // validation.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            var generationTable = Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation);
            var header = Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope);

            // WHY: Coverage participates in the active FK. The independent known-population fixture
            // changes native key state directly, without mutating EF-tracked keys or claiming D's audit.
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $$"""
                UPDATE {{generationTable}} SET `CoverageValidated` = 1
                WHERE `S0` = 2 AND `S1` = 11 AND `S2` = @graph AND `Generation` = @generation
                """;

            var value = command.CreateParameter();
            value.ParameterName = "generation";
            value.Value = generation;
            command.Parameters.Add(value);
            var graphValue = command.CreateParameter();
            graphValue.ParameterName = "graph";
            graphValue.Value = graph.Graph;
            command.Parameters.Add(graphValue);
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = $$"""
                UPDATE {{header}}
                SET `ActiveGeneration` = @generation, `ActiveShape` = `TargetShape`, `ActiveProof` = 1,
                `TargetGeneration` = NULL, `TargetShape` = NULL WHERE `S0` = 2 AND `S1` = 11 AND `S2` = @graph
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task InsertOriginalAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        INSERT INTO `StoreOriginalB` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`,
        `FromStorageId`,`ToStorageId`,`KindNumber`)
        VALUES (7,11,@physical,@name,'RESUME','second',1,@first,@second,20)
        """;

        foreach (var (name, value) in new[]
            {
                ("physical", s_original.ToString()),
                ("name", s_originalName),
                ("first", s_first.ToString()),
                ("second", s_second.ToString()),
            })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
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
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        bool self,
        CancellationToken cancellationToken,
        bool originalPresent = true,
        string mode = "direct",
        bool directed = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                if (mode is "fixed")
                {
                    ConfigureFixed(model);
                }
                else
                {
                    Configure(model, layout, named, mode);
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();

            foreach (var graph in new[] { 7L, 8L })
            {
                if (mode is not "fixed")
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        seed,
                        new InstanceRow
                        {
                            Graph = graph,
                            Tenant = 11,
                        },
                        cancellationToken);
                }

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
                        Physical = s_second,
                        Name = SecondName,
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
                        Name = "isolate",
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
                            From = mode is "joined"
                                ? "unused-from"
                                : "RESUME",
                            To = true switch
                            {
                                _ when mode is "joined" => "unused-to",
                                _ when self => FirstName,
                                _ => SecondName,
                            },
                            FromStorageId = s_first,
                            ToStorageId = self
                                ? s_first
                                : s_second,
                            KindText = directed
                                ? "d "
                                : "u ",
                            KindNumber = directed
                                ? 10
                                : 20,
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

    private static async ValueTask SeedTargetNodesAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        var source = protection.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            protection.Frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
        var batch = FixtureBatch(rows);
        var generation = FixtureTarget(protection);

        for (var index = 0; index < batch.Count; index++)
        {
            await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                generation,
                source,
                root,
                batch[index],
                cancellationToken);
        }
    }
}
