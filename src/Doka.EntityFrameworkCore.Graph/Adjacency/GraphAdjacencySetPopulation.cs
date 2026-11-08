namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds one native relation for a closed direct-integer population layout.</summary>
/// <remarks>Transport, protection, parameter binding and publication remain with the native caller.</remarks>
internal sealed class GraphAdjacencySetPopulation
{
    private readonly bool _currentRead;
    private readonly GraphModelDescriptor _definition;
    private readonly IProperty _edgeKey;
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
        _edgeKey = originals.Key!.Properties[0].Metadata;
        _from = originals.SourceKey!.Properties[0].Metadata;
        _to = originals.TargetKey!.Properties[0].Metadata;
        _currentRead = currentRead;
    }

    internal GraphSourceDescriptor OriginalSource { get; }

    private string LockClause => _currentRead
        ? " LOCK IN SHARE MODE"
        : string.Empty;

    /// <summary>Admits only mappings whose whole projection is proved by native scoped primary keys.</summary>
    internal static GraphAdjacencySetPopulation? TryCreate(
        GraphModelDescriptor definition,
        ISqlGenerationHelper sql,
        bool currentRead = false
    )
    {
        if (definition.Kind is not GraphKind.Directed
            || !definition.IsMultigraph
            || definition.GraphKeyType != typeof(long)
            || definition.NodeKeyType != typeof(long)
            || definition.EdgeKeyType != typeof(long)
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

            if (source.Metadata.BaseType is not null
                || source
                    .Metadata
                    .GetDerivedTypes()
                    .Any()
                || source.Metadata.FindDiscriminatorProperty() is not null
                || source.Metadata.GetDeclaredQueryFilters()
                    .Count
                != 0
                || GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata)
                    .Count
                != 0
                || source.PrivateProofs is not null
                || source.Roles.Any(role => role.Kind is not GraphRoleKind.DefaultOrder)
                || source.EdgeKind is not null
                || !Scalar(source.GraphKey))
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
                    && Scalar(source.Key)
                    && Scalar(source.SourceKey)
                    && Scalar(source.TargetKey)
                    && PhysicalKey(source, source.GraphKey!, source.Key!):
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

        // WHY: Every installed column must have one exact source. Unknown future layout columns
        // stay on the complete reference path rather than acquiring an implicit default here.
        // WHY: Validate each installed role completely and stop before constructing a plan with an unsupported column.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var role in new[] { GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc })
        {
            var metadata = plan.Metadata(role);

            // WHY: Stop at the first unsupported property before admitting this installed adjacency role.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var property in metadata.GetProperties())
            {
                if (property.IsNullable
                    || plan.Value(property, role, "generation") is null)
                {
                    return null;
                }
            }
        }

        return plan;
    }

    /// <summary>Rejects dangling endpoints and forbidden self edges before a set can be published.</summary>
    internal string StructureSql(
        string scope
    )
    {
        var invalid = $"""
            NOT EXISTS (SELECT 1 FROM {Address(_nodes.Metadata)} {Quote("dg_from")}
            WHERE {NodeMatch("dg_from", _from)}{LockClause})
            OR NOT EXISTS (SELECT 1
            FROM {Address(_nodes.Metadata)} {Quote("dg_to")}
            WHERE {NodeMatch("dg_to", _to)}{LockClause})
            """;

        if (!_definition.AllowSelfEdges)
        {
            invalid += $"""
                 OR {Column(OriginalSource.Metadata, _from, "dg_original")} =
                {Column(OriginalSource.Metadata, _to, "dg_original")}
                """;
        }

        return $"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {Address(OriginalSource.Metadata)} {Quote("dg_original")}
            WHERE {OriginalScope(scope)}
            AND ({invalid}){LockClause})
            THEN 0
            ELSE 1 END
            """;
    }

    internal string CountSql(
        string scope
    ) => $"""
        SELECT COUNT(*) FROM {Address(OriginalSource.Metadata)} {Quote("dg_original")}
        WHERE {OriginalScope(scope)}{LockClause}
        """;

    internal IEntityType Metadata(
        GraphAdjacencyTableRole role
    )
    {
        var table = _definition.Adjacency!.Tables.Single(item => item.Role == role);

        return _nodes.Metadata.Model.FindEntityType(table.EntityName)
            ?? throw GraphRelationalAdjacencyState.Invalid("A set population lost its declared private role.");
    }

    /// <summary>Copies only rows admitted by both native endpoint joins, retaining complete witnesses.</summary>
    internal string InsertSql(
        GraphAdjacencyTableRole role,
        string scope,
        string generation
    )
    {
        var metadata = Metadata(role);
        var columns = metadata
            .GetProperties()
            .Select(property => Column(metadata, property))
            .ToArray();

        return $"""
            INSERT INTO {Address(metadata)} ({string.Join(", ", columns)})
            {ExpectedSql(role, scope, generation)}
            """;
    }

    /// <summary>Checks complete payload equality in both directions, including extra orientations.</summary>
    internal string ExactSql(
        GraphAdjacencyTableRole role,
        string scope,
        string generation
    )
    {
        var metadata = Metadata(role);
        var expected = ExpectedSql(role, scope, generation);
        var equal = string.Join(
            " AND ",
            metadata
                .GetProperties()
                .Select(property =>
                    $"{Column(metadata, property, "dg_expected")} = {Column(metadata, property, "dg_stored")}"));

        var storedScope = $"""
            {Column(metadata, Required(metadata, "S0"), "dg_stored")} = {scope}
            AND {Column(metadata, Required(metadata, "Generation"), "dg_stored")} = {generation}
            """;

        // WHY: A freshly filled generation has no representative planner statistics. Flattening
        // NOT EXISTS into an anti-join can materialize its whole scope as an estimated one-row
        // input and rescan it for every original. The correlated scalar aggregate retains the
        // complete native identity/payload lookup. Exactly one full match is required; the reverse
        // proof below still rejects extra owners, wrong payloads and extra orientations.
        return $"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM ({expected}) {Quote("dg_expected")}
            WHERE (SELECT COUNT(*) FROM {Address(metadata)} {Quote("dg_stored")}
            WHERE {equal}{LockClause}) <> 1{LockClause}) OR EXISTS (SELECT 1 FROM {Address(metadata)}
            {Quote("dg_stored")}
            WHERE {storedScope}
            AND NOT EXISTS (SELECT 1
            FROM ({expected}) {Quote("dg_expected")}
            WHERE {equal}{LockClause}){LockClause})
            THEN 0
            ELSE 1 END
            """;
    }

    private string ExpectedSql(
        GraphAdjacencyTableRole role,
        string scope,
        string generation
    )
    {
        var metadata = Metadata(role);
        var columns = metadata
            .GetProperties()
            .Select(property => $"{Value(property, role, generation)} AS {Column(metadata, property)}");

        return $"""
            SELECT {string.Join(", ", columns)}
            FROM {Address(OriginalSource.Metadata)} {Quote("dg_original")}
            JOIN {Address(_nodes.Metadata)} {Quote("dg_from")}
            ON {NodeMatch("dg_from", _from)}
            JOIN {Address(_nodes.Metadata)} {Quote("dg_to")}
            ON {NodeMatch("dg_to", _to)}
            WHERE {OriginalScope(scope)}{LockClause}
            """;
    }

    private string? Value(
        IProperty property,
        GraphAdjacencyTableRole role,
        string generation
    )
    {
        switch (property.Name)
        {
            case "S0":
                return Column(OriginalSource.Metadata, _edgeScope, "dg_original");
            case "Generation":
                return generation;
            case "L0":
                return Column(OriginalSource.Metadata, _edgeKey, "dg_original");
            case "Source":
                return _original.Slot.ToString(CultureInfo.InvariantCulture);
            case "Kind":
                return ((byte)EdgeKind.Directed).ToString(CultureInfo.InvariantCulture);
            case "Orientation" when role is GraphAdjacencyTableRole.MultiArc:
                return "0";
        }

        for (var index = 0; index < _original.WitnessTuple.Count; index++)
        {
            if (_original.WitnessTuple[index].Name == property.Name)
            {
                return Column(OriginalSource.Metadata, _original.ScopedPrincipalTuple[index].Metadata, "dg_original");
            }
        }

        if (role is GraphAdjacencyTableRole.MultiArc)
        {
            // WHY: Use indexed traversal of the endpoint list to resolve the first matching stored adjacency
            // coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var endpointIndex = 0; endpointIndex < _definition.Adjacency!.Endpoints.Count; endpointIndex++)
            {
                var endpoint = _definition.Adjacency!.Endpoints[endpointIndex];

                var alias = endpoint.Side is GraphAdjacencyEndpointSide.From
                    ? "dg_from"
                    : "dg_to";

                for (var index = 0; index < endpoint.WitnessTuple.Count; index++)
                {
                    if (endpoint.WitnessTuple[index].Name == property.Name)
                    {
                        return Column(_nodes.Metadata, endpoint.PrincipalTuple[index].Metadata, alias);
                    }
                }

                // WHY: Keep ordered index access to resolve the first matching stored adjacency coordinate.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < endpoint.CanonicalEqualityTuple.Count; index++)
                {
                    if (endpoint.CanonicalEqualityTuple[index].Name == property.Name)
                    {
                        return Column(_nodes.Metadata, _nodeKey, alias);
                    }
                }
            }
        }

        return null;
    }

    private string NodeMatch(
        string alias,
        IProperty endpoint
    ) => $"""
        {Column(_nodes.Metadata, _nodeScope, alias)} =
        {Column(OriginalSource.Metadata, _edgeScope, "dg_original")}
        AND {Column(_nodes.Metadata, _nodeKey, alias)} =
        {Column(OriginalSource.Metadata, endpoint, "dg_original")}
        """;

    private string OriginalScope(
        string scope
    ) => $"{Column(OriginalSource.Metadata, _edgeScope, "dg_original")} = {scope}";

    private string Address(
        IEntityType metadata
    ) => _sql.DelimitIdentifier(metadata.GetTableName()!, metadata.GetSchema());

    private string Quote(
        string identifier
    ) => _sql.DelimitIdentifier(identifier);

    private string Column(
        IEntityType metadata,
        IProperty property,
        string? alias = null
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());

        return $"{(alias is null
            ? string.Empty
            : $"{Quote(alias)}.")}{Quote(
            property.GetColumnName(store)
            ?? throw GraphRelationalAdjacencyState.Invalid("A set population lost a native column."))}";
    }

    private static bool Scalar(
        GraphKeyDescriptor? key
    ) => key is
        {
            CanonicalType: { } type, BindingKind: GraphEndpointBindingKind.Direct, Components.Count: 1,
            Properties.Count: 1,
        }
        && type == typeof(long)
        && key.Components[0].Literal is null
        && key.Components[0].Path.Count == 0
        && !key.Properties[0].Metadata.IsNullable
        && key
            .Properties[0]
            .Metadata
            .GetRelationalTypeMapping()
            .Converter is null;

    private static bool PhysicalKey(
        GraphSourceDescriptor source,
        params GraphKeyDescriptor[] keys
    )
    {
        var primary = source.Metadata.FindPrimaryKey()
            ?.Properties;

        return primary is not null
            && primary.Count == keys.Length
            && keys.All(key => primary.Contains(key.Properties[0].Metadata));
    }

    private static IProperty Required(
        IEntityType metadata,
        string name
    ) => metadata.FindProperty(name)
        ?? throw GraphRelationalAdjacencyState.Invalid("A set population lost a required private coordinate.");
}
