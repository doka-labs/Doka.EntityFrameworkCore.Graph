namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains only the actual flat source metadata consumed by the narrow native recursion.</summary>
internal sealed record MySqlGraphRecursiveShape(
    GraphSourceDescriptor Node,
    GraphSourceDescriptor Edge,
    GraphSourceDescriptor? Instance
);

/// <summary>Binds a recursive shape without translating, probing or rejecting the alternative workset route.</summary>
internal static class MySqlGraphRecursiveQualification
{
    internal static MySqlGraphRecursiveShape? Bind<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var descriptor = request.Binding.Descriptor;
        var options = request.Binding.Options;

        // WHY: The endpoint status is not an edge-rule status. Mixed discriminators and
        // forbidden self edges use the workset cursor, which applies the complete shared arc rules.
        if (request.Operation is not GraphStructuralOperation.Reachability
            || descriptor.Adjacency is not null
            || options.MaxExaminedTransitions is not null
            || options.MaxRetainedSearchStates is not null
            || request.NodePredicates.Count != 0
            || request.EdgePredicates.Count != 0
            || request.NodeDataPredicates.Count != 0
            || request.EdgeDataPredicates.Count != 0
            || descriptor.Kind is GraphKind.Mixed
            || !descriptor.Rules.AllowSelfLoops)
        {
            return null;
        }

        var nodes = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        var edges = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .ToArray();

        var instances = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Instance)
            .ToArray();

        if (nodes.Length != 1
            || edges.Length != 1
            || instances.Length > 1
            || nodes[0].Key is not { Components.Count: > 0 } nodeKey
            || edges[0].SourceKey is not { BindingKind: GraphEndpointBindingKind.Direct } from
            || edges[0].TargetKey is not { BindingKind: GraphEndpointBindingKind.Direct } to
            || from.Components.Count != nodeKey.Components.Count
            || to.Components.Count != nodeKey.Components.Count)
        {
            return null;
        }

        var consumed = instances.Length == 0
            ? new[] { nodes[0], edges[0] }
            : new[] { nodes[0], edges[0], instances[0] };

        for (var index = 0; index < consumed.Length; index++)
        {
            var source = consumed[index];
            var metadata = source.Metadata;

            if (source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter)
                || metadata.BaseType is not null
                || metadata
                    .GetDerivedTypes()
                    .Any()
                || metadata.IsOwned()
                || metadata.GetDeclaredQueryFilters()
                    .Count
                != 0
                || metadata.GetSqlQuery() is not null
                || metadata.GetViewName() is not null)
            {
                return null;
            }

            var tables = metadata
                .GetTableMappings()
                .ToArray();

            if (tables.Length != 1
                || tables[0]
                    .Table
                    .EntityTypeMappings
                    .Count()
                != 1)
            {
                return null;
            }
        }

        var header = descriptor.Workset.Model.FindEntityType(descriptor.Workset.HeaderEntityName);

        return header?.FindProperty("EndpointIntegrityValid")
                ?.ClrType
            == typeof(bool)
                ? new MySqlGraphRecursiveShape(nodes[0], edges[0], instances.FirstOrDefault())
                : null;
    }
}
