namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        CancellationToken cancellationToken,
        bool initialize = true,
        bool fixedInstance = false,
        bool nested = false,
        bool joined = false,
        string family = "same",
        bool present = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                layout,
                named,
                fixedInstance,
                nested,
                joined,
                family),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            var rows = KnownFixtureRows(family, present);

            if (layout is "none")
            {
                seed.AddRange(rows);
                await seed.SaveChangesAsync(cancellationToken);
            }
            else
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(seed, rows[index], cancellationToken);
                }
            }

            if (layout is not "none" && initialize)
            {
                await InitializeKnownRelationAsync(seed, named, present, cancellationToken);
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Builds an explicit zero/one-original fixture relation independently of the production rebuild.
    /// </summary>
    private static async Task InitializeKnownRelationAsync(
        NativeContext context,
        bool named,
        bool present,
        CancellationToken cancellationToken
    )
    {
        var descriptor = GraphModelMapping.Get(
            context.Model,
            named
                ? typeof(GuardNamedGraph)
                : typeof(GuardSimpleGraph));

        var adjacency = descriptor.Adjacency!;
        var shape = descriptor.StorageShape!;
        var headerRole = adjacency.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Scope);
        var generationRole = adjacency.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Generation);
        var header = ScopeValues(descriptor);
        header.Add("NextGeneration", 3UL);
        await NativeDatabase.InsertMappedFixtureRowAsync(context, headerRole.EntityName, header, cancellationToken);
        List<Dictionary<string, object>> generations = [];

        foreach (var number in new[] { 1UL, 2UL })
        {
            var generation = KnownGenerationRow(descriptor, shape, number);
            await NativeDatabase.InsertMappedFixtureRowAsync(
                context,
                generationRole.EntityName,
                generation,
                cancellationToken);

            generations.Add(generation);
        }

        var compact = adjacency.Tables.SingleOrDefault(role => role.Role is GraphAdjacencyTableRole.CompactNode);

        var nodes = new Dictionary<(ulong Generation, Guid Principal), Dictionary<string, object>>();

        if (compact is not null)
        {
            var witness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

            foreach (var number in new[] { 1UL, 2UL })
            {
                foreach (var pair in new[] { (s_firstNode, FirstName), (s_secondNode, SecondName) })
                {
                    var node = KnownCompactNodeRow(descriptor, witness, number, pair.Item1, pair.Item2);
                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        context,
                        compact.EntityName,
                        node,
                        cancellationToken,
                        "Node");

                    nodes.Add((number, pair.Item1), node);
                }
            }
        }

        if (present)
        {
            await SeedKnownOriginalAsync(context, descriptor, nodes, cancellationToken);
        }

        // WHY: This independent setup has exactly two participating nodes and either no original
        // or one explicitly known reversed original. Bootstrap itself always writes coverage zero.
        var firstCount = await context
            .Set<GuardOriginalA>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .CountAsync(cancellationToken);

        var secondCount = await context
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .CountAsync(cancellationToken);

        var arcRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcCount = await CountRoleAsync(context, descriptor, arcRole, cancellationToken);

        EnsureCompleteFixtureRelation(firstCount, secondCount, arcCount, present);

        // WHY: Coverage participates in the generation's native referenced key. Update the
        // verified database state directly while Active is still NULL; EF cannot mutate a tracked key.
        // The independent oracle does not leave tracked private rows after the native transition.
        var covered = await ExecuteSetupAsync(
            context,
            $$"""
            UPDATE {{
                Table(context, descriptor, GraphAdjacencyTableRole.Generation)
            }} SET `CoverageValidated` = 1 WHERE `Generation` IN (1,2)
            """,
            [],
            cancellationToken);

        if (covered != generations.Count)
        {
            throw new InvalidOperationException("The fixture did not validate its exact complete generation set.");
        }

        var (parameters, predicates) = ScopeActivationPredicates(context, headerRole, header, shape);

        var activated = await ExecuteSetupAsync(
            context,
            $$"""
            UPDATE {{Table(context, descriptor, GraphAdjacencyTableRole.Scope)}}
            SET `ActiveGeneration` = 2, `ActiveShape` = @shape, `ActiveProof` = 1
            WHERE {{string.Join(" AND ", predicates)}} AND `ActiveGeneration` IS NULL
            """,
            parameters,
            cancellationToken);

        if (activated != 1)
        {
            throw new InvalidOperationException("The fixture did not activate its one validated scope tuple.");
        }
    }

    private static List<object> KnownFixtureRows(
        string family,
        bool present
    )
    {
        List<object> rows = [];

        foreach (var graph in new[] { 7L, 8L })
        {
            rows.AddRange(ScopeFixtureRows(graph, family));
        }

        if (present)
        {
            rows.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = SecondName,
                    To = FirstName,
                    FromStorageId = s_secondNode,
                    ToStorageId = s_firstNode,
                    Enabled = true,
                    Payload = "protected-original",
                });
        }

        return rows;
    }

    private static List<object> ScopeFixtureRows(
        long graph,
        string family
    )
    {
        List<object> rows =
        [
            new GuardScope
            {
                Graph = graph,
                Tenant = 1,
                Sentinel = 1,
            },
            new GuardNode
            {
                Graph = graph,
                Tenant = 1,
                StorageId = s_firstNode,
                Name = FirstName,
                Enabled = true,
                Payload = "first",
            },
            new GuardNode
            {
                Graph = graph,
                Tenant = 1,
                StorageId = s_secondNode,
                Name = SecondName,
                Enabled = true,
                Payload = "second",
            },
        ];

        if (family is not "same")
        {
            rows.Add(
                new GuardOtherNode
                {
                    Graph = graph,
                    Tenant = 1,
                    StorageId = s_firstNode,
                    Name = FirstName,
                    Enabled = true,
                });

            rows.Add(
                new GuardOtherNode
                {
                    Graph = graph,
                    Tenant = 1,
                    StorageId = s_secondNode,
                    Name = SecondName,
                    Enabled = true,
                });
        }

        rows.Add(
            new GuardOriginalB
            {
                Graph = graph,
                Tenant = 1,
                StorageId = s_firstNode,
                Name = "0",
                From = "0",
                To = "0",
                FromStorageId = s_firstNode,
                ToStorageId = s_secondNode,
                Enabled = false,
                Payload = "lower-fence",
            });

        rows.Add(
            new GuardOriginalB
            {
                Graph = graph,
                Tenant = 1,
                StorageId = s_secondNode,
                Name = "zzzz",
                From = "zzzz",
                To = "zzzz",
                FromStorageId = s_firstNode,
                ToStorageId = s_secondNode,
                Enabled = false,
                Payload = "upper-fence",
            });

        return rows;
    }

    private static Dictionary<string, object> KnownGenerationRow(
        GraphModelDescriptor descriptor,
        GraphStorageShape shape,
        ulong number
    )
    {
        var generation = ScopeValues(descriptor);
        generation.Add("Generation", number);
        generation.Add("ShapeFormat", shape.Format);
        generation.Add("ShapeDigest", Convert.FromHexString(shape.DigestHex));
        generation.Add("ShapeDocument", Encoding.UTF8.GetBytes(shape.Document));
        generation.Add("CoverageValidated", (byte)0);

        return generation;
    }

    private static Dictionary<string, object> KnownCompactNodeRow(
        GraphModelDescriptor descriptor,
        GraphAdjacencyEndpointWitnessDescriptor witness,
        ulong number,
        Guid principal,
        string name
    )
    {
        var node = ScopeValues(descriptor);
        node.Add("Generation", number);
        var key = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
            .Key!;

        var indexedComponents = key.Components;

        // WHY: Populate native node coordinates in the declared canonical component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            node.Add(
                "N" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] is nameof(GuardNodeKey.Kind)
                    ? (byte)7
                    : name);
        }

        for (var index = 0; index < witness.PrincipalTuple.Count; index++)
        {
            node[witness.WitnessTuple[index].Name] = witness.PrincipalTuple[index].Name switch
            {
                nameof(GuardNode.Graph) => 7L,
                nameof(GuardNode.Tenant) => 1L,
                nameof(GuardNode.Name) => name,
                nameof(GuardNode.StorageId) => principal,
                _ => throw new InvalidOperationException("The fixture omitted a real endpoint witness."),
            };
        }

        return node;
    }

    private static void EnsureCompleteFixtureRelation(
        int firstCount,
        int secondCount,
        long arcCount,
        bool present
    )
    {
        if (firstCount != 0
            || secondCount
            != (present
                ? 1
                : 0)
            || arcCount
            != (present
                ? 4
                : 0))
        {
            throw new InvalidOperationException("The explicit fixture relation differs from its complete population.");
        }
    }

    private static (List<MySqlGraphParameter> Parameters, List<string> Predicates) ScopeActivationPredicates(
        NativeContext context,
        GraphAdjacencyTableDescriptor headerRole,
        Dictionary<string, object> header,
        GraphStorageShape shape
    )
    {
        var headerMetadata = context.Model.FindEntityType(headerRole.EntityName)!;
        List<MySqlGraphParameter> parameters =
        [
            new(
                "shape",
                headerMetadata.FindProperty("ActiveShape")!.GetRelationalTypeMapping(),
                Convert.FromHexString(shape.DigestHex),
                false),
        ];

        var store = StoreObjectIdentifier.Table(headerRole.TableName, headerRole.Schema);
        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> predicates = [];

        var keyProperties = headerMetadata.FindPrimaryKey()!.Properties;

        // WHY: Bind scope predicates in the declared header primary-key tuple order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < keyProperties.Count; propertyIndex++)
        {
            var property = keyProperties[propertyIndex];
            var name = "scope" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), header[property.Name], false));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        return (parameters, predicates);
    }
}
