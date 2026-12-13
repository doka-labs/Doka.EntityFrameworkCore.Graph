namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphAdjacencySetPopulation
{
    private string LockClause => _currentRead
        ? " LOCK IN SHARE MODE"
        : string.Empty;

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
        string generation,
        string selection = ""
    )
    {
        var metadata = Metadata(role);
        var columns = metadata
            .GetProperties()
            .Select(property => Column(metadata, property))
            .ToArray();

        return $"""
            INSERT INTO {Address(metadata)} ({string.Join(", ", columns)})
            {ExpectedSql(role, scope, generation, selection)}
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
        var equal = EqualColumns(metadata);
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

    private string EqualColumns(
        IEntityType metadata
    ) => string.Join(
            " AND ",
            metadata
                .GetProperties()
                .Select(property =>
                    $"{Column(metadata, property, "dg_expected")} = {Column(metadata, property, "dg_stored")}"));

    private string ExpectedSql(
        GraphAdjacencyTableRole role,
        string scope,
        string generation,
        string selection = ""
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
            WHERE {OriginalScope(scope)}{selection}{LockClause}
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
            case "L0" when _edgeKey is not null:
                return Column(OriginalSource.Metadata, _edgeKey, "dg_original");
            case "Source":
                return _original.Slot.ToString(CultureInfo.InvariantCulture);
            case "Kind":
                return ((byte)EdgeKind.Directed).ToString(CultureInfo.InvariantCulture);
            case "Orientation" when role is GraphAdjacencyTableRole.MultiArc or GraphAdjacencyTableRole.SimpleArc:
                return "0";
        }

        for (var index = 0; index < _original.WitnessTuple.Count; index++)
        {
            if (_original.WitnessTuple[index].Name == property.Name)
            {
                return Column(OriginalSource.Metadata, _original.ScopedPrincipalTuple[index].Metadata, "dg_original");
            }
        }

        if (role is GraphAdjacencyTableRole.MultiArc or GraphAdjacencyTableRole.SimpleArc)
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
        && (type == typeof(long) || type == typeof(int) || type == typeof(string))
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
            && primary.All(property => keys.Any(key => property == key.Properties[0].Metadata));
    }

    private static IProperty Required(
        IEntityType metadata,
        string name
    ) => metadata.FindProperty(name)
        ?? throw GraphRelationalAdjacencyState.Invalid("A set population lost a required private coordinate.");
}
