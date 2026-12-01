namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    internal static GraphBoundAdjacency? Bind(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Adjacency is not { } declaration)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(declaration.TablePrefix)
            || (declaration.Schema is not null && string.IsNullOrWhiteSpace(declaration.Schema)))
        {
            throw Conflict("Selected adjacency requires an explicit nonempty table prefix and valid schema.");
        }

        var allNodes = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .OrderBy(source => source.Path, StringComparer.Ordinal)
            .ToArray();

        var nodes = allNodes
            .Where((source, index) => allNodes
                .Take(index)
                .All(previous =>
                    !(previous.EntityType == source.EntityType
                        && SameKey(previous.GraphKey, source.GraphKey)
                        && SameKey(previous.Key, source.Key))))
            .ToArray();

        for (var index = 0; index < nodes.Length; index++)
        {
            for (var other = index + 1; other < nodes.Length; other++)
            {
                var left = nodes[index].Key!;
                var right = nodes[other].Key!;

                if (left
                    .Components
                    .Where(component => component.Literal is not null)
                    .All(component =>
                        !(right.Components[component.Index].Literal is { } literal && component.Literal != literal)))
                {
                    throw Conflict("Distinct endpoint populations require a closed disjoint canonical selection.");
                }
            }
        }

        var scope = nodes[0].GraphKey?.Components ?? [];
        var nodeKey = nodes[0].Key ?? throw Conflict("Adjacency needs the complete existing node identity.");
        List<GraphBoundAdjacencyEndpoint> endpoints = [];

        for (var index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            var key = node.Key ?? throw Conflict("A node source lost its canonical key binding.");
            var localScope = node.GraphKey?.Properties ?? [];
            var physical = node.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Conflict("An adjacency node witness requires its actual physical primary key.");

            var principal = GraphIndexPlanner.Tuple(GraphIndexPlanner.Tuple(localScope, key.Properties), physical);
            RequirePrincipal(node.EntityType, principal);
            endpoints.Add(
                new GraphBoundAdjacencyEndpoint(index + 1, node, localScope, principal)
                {
                    SelectedKind = key.Components.FirstOrDefault(component => component.Path is ["Kind"])
                        ?.Literal,
                });
        }

        var originals = BindOriginals(definition);

        return new GraphBoundAdjacency(
            definition,
            declaration,
            scope,
            nodeKey.Components,
            originals,
            endpoints.AsReadOnly(),
            declaration.CompactNodes,
            declaration.CompactOriginals);
    }

    /// <summary>Groups physical originals and preserves their complete declared witness keys.</summary>
    private static ReadOnlyCollection<GraphBoundAdjacencyOriginal> BindOriginals(
        GraphBoundDefinition definition
    )
    {
        List<List<GraphBoundSource>> originalGroups = [];

        foreach (var source in definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .OrderBy(
                source => PhysicalTable(
                        source.EntityType,
                        source.EntityType.FindPrimaryKey()
                            ?.Properties
                        ?? [])
                    .Schema,
                StringComparer.Ordinal)
            .ThenBy(source => source.EntityType.GetTableName(), StringComparer.Ordinal)
            .ThenBy(source => source.Path, StringComparer.Ordinal))
        {
            var group = originalGroups.FirstOrDefault(group => SameOriginal(group[0], source));

            if (group is null)
            {
                originalGroups.Add([source]);
            }
            else
            {
                group.Add(source);
            }
        }

        var originals = new List<GraphBoundAdjacencyOriginal>(originalGroups.Count);

        for (var index = 0; index < originalGroups.Count; index++)
        {
            var group = originalGroups[index];
            var source = group[0];
            var physical = source.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Conflict("An original witness requires its existing physical primary key.");

            var localScope = source.GraphKey?.Properties ?? [];
            var logical = definition.IsMultigraph
                ? source.Key?.Properties ?? []
                : [];

            var principal = GraphIndexPlanner.Tuple(GraphIndexPlanner.Tuple(localScope, logical), physical);
            RequirePrincipal(source.EntityType, principal);
            originals.Add(
                new GraphBoundAdjacencyOriginal(
                    index + 1,
                    group.AsReadOnly(),
                    PhysicalTable(source.EntityType, principal),
                    localScope,
                    logical,
                    physical,
                    principal));
        }

        return originals.AsReadOnly();
    }
}
