namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds one native relation for a closed direct scalar population layout.</summary>
/// <remarks>Transport, protection, parameter binding and publication remain with the native caller.</remarks>
internal sealed partial class GraphAdjacencySetPopulation
{
    private readonly bool _currentRead;
    private readonly GraphModelDescriptor _definition;
    private readonly IProperty? _edgeKey;
    private readonly IProperty _edgeScope;
    private readonly IProperty _from;
    private readonly IProperty _nodeKey;
    private readonly IProperty _nodeScope;
    private readonly GraphSourceDescriptor _nodes;
    private readonly GraphAdjacencyOriginalDescriptor _original;
    private readonly ISqlGenerationHelper _sql;
    private readonly IProperty _to;

    private GraphAdjacencySetPopulation(
        GraphModelDescriptor definition,
        ISqlGenerationHelper sql,
        GraphSourceDescriptor nodes,
        GraphSourceDescriptor originals,
        GraphAdjacencyOriginalDescriptor original,
        bool currentRead
    )
    {
        _definition = definition;
        _sql = sql;
        _nodes = nodes;
        OriginalSource = originals;
        _original = original;
        _nodeScope = nodes.GraphKey!.Properties[0].Metadata;
        _nodeKey = nodes.Key!.Properties[0].Metadata;
        _edgeScope = originals.GraphKey!.Properties[0].Metadata;
        _edgeKey = originals.Key?.Properties[0].Metadata;
        _from = originals.SourceKey!.Properties[0].Metadata;
        _to = originals.TargetKey!.Properties[0].Metadata;
        _currentRead = currentRead;
        Roles = definition.IsMultigraph
            ? [GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc]
            : [GraphAdjacencyTableRole.SimpleArc];

        Coordinates = originals.Metadata.FindPrimaryKey()!
            .Properties
            .Where(property => property != _edgeScope)
            .ToArray();
    }

    internal GraphSourceDescriptor OriginalSource { get; }

    internal GraphAdjacencyTableRole[] Roles { get; }

    /// <summary>Identifies originals within an already bound instance, in physical key order.</summary>
    private IProperty[] Coordinates { get; }

    /// <summary>Admits only mappings whose whole projection is proved by native scoped primary keys.</summary>
    internal static GraphAdjacencySetPopulation? TryCreate(
        GraphModelDescriptor definition,
        ISqlGenerationHelper sql,
        bool currentRead = false
    )
    {
        if (definition.Kind is not GraphKind.Directed
            || definition.Sources.Count != 3
            || definition.PrivateInstanceProofs is not null
            || definition.HostReadProofs.Count != 0
            || definition.Adjacency is not { } adjacency
            || adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode
                or GraphAdjacencyTableRole.CompactOriginal))
        {
            return null;
        }

        GraphSourceDescriptor? nodes = null;
        GraphSourceDescriptor? edges = null;
        var instances = 0;

        // WHY: Keep ordered index access to validate source support before constructing the adjacency plan.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];

            if (!IsPlainSource(source))
            {
                return null;
            }

            // WHY: The automatically supplied default order controls result presentation, not
            // source participation or original payload. Set population preserves native identities
            // and has no generated references whose attribution could depend on that order.
            switch (source.Kind)
            {
                case GraphSourceKind.Instance when PhysicalKey(source, source.GraphKey!):
                    instances++;
                    break;
                case GraphSourceKind.Node or GraphSourceKind.HostNode when nodes is null
                    && Scalar(source.Key)
                    && PhysicalKey(source, source.GraphKey!, source.Key!):
                    nodes = source;
                    break;
                case GraphSourceKind.Edge when edges is null
                    && Scalar(source.SourceKey)
                    && Scalar(source.TargetKey)
                    && (definition.IsMultigraph
                        ? Scalar(source.Key) && PhysicalKey(source, source.GraphKey!, source.Key!)
                        : PhysicalKey(source, source.GraphKey!, source.SourceKey!, source.TargetKey!)):
                    edges = source;
                    break;
                default:
                    return null;
            }
        }

        if (instances != 1
            || nodes is null
            || edges is null
            || adjacency.Originals.Count != 1
            || adjacency.Originals[0].SourcePaths.Count != 1
            || adjacency
                .Originals[0]
                .SourcePaths[0]
            != edges.Path
            || adjacency.Endpoints.Count != 2
            || adjacency.Endpoints.Any(endpoint => endpoint.NodeSourcePath != nodes.Path
                || endpoint.SelectedKind is not null
                || !Scalar(endpoint.CanonicalKey)))
        {
            return null;
        }

        var plan = new GraphAdjacencySetPopulation(definition, sql, nodes, edges, adjacency.Originals[0], currentRead);

        return plan.SuppliesEveryColumn()
            ? plan
            : null;
    }

    private static bool IsPlainSource(
        GraphSourceDescriptor source
    ) => source.Metadata.BaseType is null
        && !source
            .Metadata
            .GetDerivedTypes()
            .Any()
        && source.Metadata.FindDiscriminatorProperty() is null
        && source.Metadata.GetDeclaredQueryFilters()
            .Count
        == 0
        && GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata)
            .Count
        == 0
        && source.PrivateProofs is null
        && source.Roles.All(role => role.Kind is GraphRoleKind.DefaultOrder)
        && source.EdgeKind is null
        && Scalar(source.GraphKey);

    /// <summary>Requires one exact source for every installed owner and arc column.</summary>
    private bool SuppliesEveryColumn()
    {
        // WHY: Every installed column must have one exact source. Unknown future layout columns
        // stay on the complete reference path rather than acquiring an implicit default here.
        // WHY: Validate each installed role completely and stop before constructing a plan with an unsupported column.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var role in Roles)
        {
            var metadata = Metadata(role);

            // WHY: Stop at the first unsupported property before admitting this installed adjacency role.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var property in metadata.GetProperties())
            {
                if (property.IsNullable
                    || Value(property, role, "generation") is null)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
