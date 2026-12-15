namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    /// <summary>
    /// Persists two explicit orientations of the fixture's reversed original in each retained generation.
    /// </summary>
    private static async Task SeedKnownOriginalAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        Dictionary<(ulong Generation, Guid Principal), Dictionary<string, object>> nodes,
        CancellationToken cancellationToken
    )
    {
        var adjacency = descriptor.Adjacency!;
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge
            && candidate.Metadata.ClrType == typeof(GuardOriginalB));

        var arcRole = descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcTable = adjacency.Tables.Single(table => table.Role == arcRole);
        var ownerTable = adjacency.Tables.Single(table => table.Role
            == (descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiOwner
                : GraphAdjacencyTableRole.SimpleArc));

        var originalMap =
            adjacency.Tables.SingleOrDefault(table => table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));

        foreach (var generation in new[] { 1UL, 2UL })
        {
            Dictionary<string, object>? mappedOriginal = null;

            if (originalMap is not null)
            {
                mappedOriginal = KnownOriginalRow(descriptor, generation);
                AddLogicalLocator(mappedOriginal, descriptor, source);
                AddOriginalWitness(mappedOriginal, context, original);
                await NativeDatabase.InsertMappedFixtureRowAsync(
                    context,
                    originalMap.EntityName,
                    mappedOriginal,
                    cancellationToken,
                    "Original");
            }

            if (descriptor.IsMultigraph)
            {
                var owner = KnownOriginalRow(descriptor, generation);
                owner.Add("Kind", (byte)EdgeKind.Undirected);
                AddLogicalLocator(owner, descriptor, source);
                AddOriginalReference(owner, mappedOriginal, context, original);
                await NativeDatabase.InsertMappedFixtureRowAsync(
                    context,
                    ownerTable.EntityName,
                    owner,
                    cancellationToken);
            }

            // WHY: These are independent expected fixture directions, not GraphArcSet output.
            // Orientation zero preserves the actual B original (second -> first); one reverses it.
            foreach (var orientation in new[] { (byte)0, (byte)1 })
            {
                var from = orientation == 0
                    ? s_secondNode
                    : s_firstNode;

                var to = orientation == 0
                    ? s_firstNode
                    : s_secondNode;

                var arc = KnownOriginalRow(descriptor, generation);
                arc.Add("Kind", (byte)EdgeKind.Undirected);
                arc.Add("Orientation", orientation);
                AddLogicalLocator(arc, descriptor, source);

                if (!descriptor.IsMultigraph)
                {
                    AddOriginalReference(arc, mappedOriginal, context, original);
                }

                if (nodes.Count > 0)
                {
                    arc.Add("FromNode", nodes[(generation, from)]["Node"]);
                    arc.Add("ToNode", nodes[(generation, to)]["Node"]);
                }
                else
                {
                    AddCanonicalEndpoint(arc, descriptor, "F", from);
                    AddCanonicalEndpoint(arc, descriptor, "T", to);
                    AddEndpointWitnesses(arc, adjacency, from, to);
                }

                await NativeDatabase.InsertMappedFixtureRowAsync(context, arcTable.EntityName, arc, cancellationToken);
            }
        }
    }

    private static Dictionary<string, object> KnownOriginalRow(
        GraphModelDescriptor descriptor,
        ulong generation
    )
    {
        var row = ScopeValues(descriptor);
        row.Add("Generation", generation);

        return row;
    }

    private static void AddLogicalLocator(
        Dictionary<string, object> row,
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source
    )
    {
        if (!descriptor.IsMultigraph)
        {
            return;
        }

        var indexedComponents = source.Key!.Components;

        // WHY: Populate native locator columns in the declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            row.Add(
                "L" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(GuardEdgeKey.Kind) => (byte)9,
                    nameof(GuardEdgeKey.Name) => "e" + (char)0x0301 + "dge ",
                    _ => throw new InvalidOperationException("The fixture omitted a logical original coordinate."),
                });
        }
    }

    private static void AddOriginalReference(
        Dictionary<string, object> row,
        Dictionary<string, object>? map,
        NativeContext context,
        GraphAdjacencyOriginalDescriptor original
    )
    {
        if (map is not null)
        {
            row.Add("Original", map["Original"]);

            return;
        }

        AddOriginalWitness(row, context, original);
    }

    private static void AddOriginalWitness(
        Dictionary<string, object> row,
        NativeContext context,
        GraphAdjacencyOriginalDescriptor original
    )
    {
        var entity = context.Model.FindEntityType(original.WitnessTuple[0].EntityName)!;

        if (entity.FindProperty("Source") is not null)
        {
            row.Add("Source", original.Slot);
        }

        for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
        {
            row[original.WitnessTuple[index].Name] = original.ScopedPrincipalTuple[index].Name switch
            {
                nameof(GuardOriginalB.Graph) => 7L,
                nameof(GuardOriginalB.Tenant) => 1L,
                nameof(GuardOriginalB.StorageId) => s_originalId,
                nameof(GuardOriginalB.Name) => "e" + (char)0x0301 + "dge ",
                _ => throw new InvalidOperationException("The fixture omitted an original witness coordinate."),
            };
        }
    }

    private static void AddCanonicalEndpoint(
        Dictionary<string, object> row,
        GraphModelDescriptor descriptor,
        string prefix,
        Guid principal
    )
    {
        var indexedComponents = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode)
            .Key!.Components;

        // WHY: Write canonical endpoint coordinates in their declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            row.Add(
                prefix + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(GuardNodeKey.Kind) => (byte)7,
                    nameof(GuardNodeKey.Name) => principal == s_firstNode
                        ? FirstName
                        : SecondName,
                    _ => throw new InvalidOperationException("The fixture omitted a canonical endpoint coordinate."),
                });
        }
    }

    private static void AddEndpointWitnesses(
        Dictionary<string, object> arc,
        GraphAdjacencyDescriptor adjacency,
        Guid from,
        Guid to
    )
    {
        foreach (var endpoint in adjacency.Endpoints.Where(endpoint
            => endpoint.Side is GraphAdjacencyEndpointSide.From or GraphAdjacencyEndpointSide.To))
        {
            var principal = endpoint.Side is GraphAdjacencyEndpointSide.From
                ? from
                : to;

            for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
            {
                arc[endpoint.WitnessTuple[index].Name] = EndpointPrincipal(
                    endpoint.PrincipalTuple[index].Name,
                    principal);
            }
        }
    }

    private static object EndpointPrincipal(
        string name,
        Guid principal
    ) => name switch
    {
        nameof(GuardNode.Graph) => 7L,
        nameof(GuardNode.Tenant) => 1L,
        nameof(GuardNode.StorageId) => principal,
        nameof(GuardNode.Name) => principal == s_firstNode
            ? FirstName
            : SecondName,
        _ => throw new InvalidOperationException("The fixture omitted a complete endpoint witness."),
    };

    private static Dictionary<string, object> ScopeValues(
        GraphModelDescriptor descriptor
    )
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var key = descriptor
            .Sources
            .Select(source => source.GraphKey)
            .First(candidate => candidate is not null)!;

        var indexedComponents = key.Components;

        // WHY: Populate native scope coordinates in the declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            values.Add(
                "S" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(GuardScopeKey.Domain) => (object)(byte)4,
                    nameof(GuardScopeKey.Tenant) => 1L,
                    nameof(GuardScopeKey.Graph) => 7L,
                    _ => throw new InvalidOperationException("The fixture omitted a real scope coordinate."),
                });
        }

        return values;
    }

    private static PlannedOperation Operation(
        NativeContext context,
        bool named,
        bool self,
        bool reverse = false,
        string namedKey = "EDGE"
    )
    {
        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(
            7,
            self
                ? FirstName
                : SecondName);

        if (reverse)
        {
            (from, to) = (to, from);
        }

        var structure = new EdgeInput<GuardNodeKey>(from, to);

        if (named)
        {
            var binding = context
                .Graph<GuardNamedGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
                binding,
                new GuardEdgeKey(9, namedKey),
                structure,
                default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simpleBinding = context
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var simple = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            simpleBinding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            structure,
            default);

        return new PlannedOperation(
            simpleBinding.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, simple, cancellationToken));
    }

    private static PlannedOperation Removal(
        NativeContext context,
        bool named
    )
    {
        if (named)
        {
            var binding = context
                .Graph<GuardNamedGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
                binding,
                new GuardEdgeKey(9, "EDGE"),
                default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simpleBinding = context
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var simple = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            simpleBinding,
            new SimpleEdgeKey<GuardNodeKey>(
                new GuardNodeKey(7, "RESUME"),
                new GuardNodeKey(7, SecondName),
                EdgeKind.Undirected),
            default);

        return new PlannedOperation(
            simpleBinding.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, simple, cancellationToken));
    }
}
