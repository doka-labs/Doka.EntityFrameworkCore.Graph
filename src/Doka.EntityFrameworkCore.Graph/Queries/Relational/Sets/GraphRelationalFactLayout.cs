namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Proves the native joins identify exactly one original and one principal on either side.</summary>
internal static class GraphRelationalFactLayout
{
    internal static bool Covers(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge
    ) => node.GraphKey?.Components.Count == edge.GraphKey?.Components.Count
        && PhysicalSource(node)
        && PhysicalSource(edge)
        && CoversPrimaryKey(node, node.Key!, null)
        && CoversPrimaryKey(edge, edge.SourceKey!, edge.TargetKey!)
        && SameDomain(node.Key!, edge.SourceKey!)
        && SameDomain(node.Key!, edge.TargetKey!)
        && (node.GraphKey is null || SameDomain(node.GraphKey, edge.GraphKey!));

    private static bool PhysicalSource(
        GraphSourceDescriptor source
    )
    {
        var metadata = source.Metadata;

        // WHY: An optional dependent may be absent even when its shared table row exists. Only an
        // independent physical table has the exact row membership used by the direct native joins.
        var mappings = metadata.GetTableMappings().Take(2).ToArray();

        return mappings is [{ Table.IsShared: false } mapping]
            && !mapping.Table.IsOptional(metadata)
            && !metadata.IsOwned()
            && metadata.BaseType is null
            && !metadata.GetDerivedTypes().Any()
            && metadata.GetDeclaredQueryFilters().Count == 0
            && metadata.GetTableName() is not null
            && metadata.GetViewName() is null
            && metadata.GetSqlQuery() is null
            && metadata.GetFunctionName() is null
            && !source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter);
    }

    private static bool CoversPrimaryKey(
        GraphSourceDescriptor source,
        GraphKeyDescriptor first,
        GraphKeyDescriptor? second
    )
    {
        if (source.Metadata.FindPrimaryKey() is not { } primary)
        {
            return false;
        }

        var properties = (source.GraphKey?.Properties ?? [])
            .Concat(first.Properties)
            .Concat(second?.Properties ?? []);

        // WHY: A physical surrogate outside the mapped tuple could hide conflicting logical claims.
        return properties.Select(property => property.Metadata).ToHashSet().SetEquals(primary.Properties);
    }

    private static bool SameDomain(
        GraphKeyDescriptor first,
        GraphKeyDescriptor second
    )
    {
        if (first.Components.Count != second.Components.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Components.Count; index++)
        {
            if (first.Components[index].Property is not { IsNullable: false } left
                || second.Components[index].Property is not { IsNullable: false } right
                || left.ClrType != right.ClrType
                || left.ClrType.IsEnum
                || Type.GetTypeCode(left.ClrType) is not (TypeCode.String or TypeCode.Int32 or TypeCode.Int64)
                || left.Metadata.GetRelationalTypeMapping().Converter is not null
                || right.Metadata.GetRelationalTypeMapping().Converter is not null
                || left.NativeFacts is not [{ ColumnName: not null } a]
                || right.NativeFacts is not [{ ColumnName: not null } b]
                || a.ColumnType != b.ColumnType
                || a.Collation != b.Collation)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Projects canonical principal values, preserving edge orientation independently of traversal.</summary>
    internal static string Projection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool oriented,
        bool exposeMissing = false
    ) => BuildProjection(tables, node, edge, direction, oriented, exposeMissing, null);

    /// <summary>Exposes the raw incident key only for comparison with a known principal frontier.</summary>
    internal static string FrontierProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        string indexHint
    ) => BuildProjection(tables, node, edge, direction, false, true, indexHint);

    private static string BuildProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool oriented,
        bool exposeMissing,
        string? frontierIndexHint
    )
    {
        var graph = tables.GraphValues().ToArray();
        var forward = direction is GraphTraversalDirection.Forward;
        var nodes = Table(node);
        var key = node.Key!;
        List<string> columns = [];
        List<string> from = [];
        List<string> to = [];
        List<string> scope = [];

        for (var index = 0; index < graph.Length; index++)
        {
            var graphColumn = Column(node.GraphKey!, index);
            var inventory = Column(edge.GraphKey!, index);
            scope.Add($"e.{inventory} = {graph[index]}");
            from.Add($"s.{graphColumn} = e.{inventory}");
            to.Add($"t.{graphColumn} = e.{inventory}");
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var column = Column(key, index);
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            from.Add($"e.{Column(edge.SourceKey!, index)} = s.{column}");
            to.Add($"e.{Column(edge.TargetKey!, index)} = t.{column}");

            if (oriented)
            {
                columns.Add($"""s.{column} AS {tables.Quote("S" + suffix)}""");
                columns.Add($"""t.{column} AS {tables.Quote("T" + suffix)}""");
            }

            // WHY: A join from a known principal can seek the edge directly on its foreign key.
            // That raw key is only a comparison operand. The caller must publish the principal spelling.
            var origin = frontierIndexHint is not null
                ? $"e.{Column(forward ? edge.SourceKey! : edge.TargetKey!, index)}"
                : $"{(forward ? "s" : "t")}.{column}";

            columns.Add($"""{origin} AS {tables.Quote("O" + suffix)}""");
            columns.Add($"""{(forward ? "t" : "s")}.{column} AS {tables.Quote("K" + suffix)}""");
        }

        if (oriented)
        {
            columns.Add($"""{(int)EdgeKind.Directed} AS {tables.Quote("Kind")}""");
        }

        var join = exposeMissing ? "LEFT JOIN" : "JOIN";
        var predicate = scope.Count == 0 ? "1 = 1" : string.Join(" AND ", scope);

        if (frontierIndexHint is not null)
        {
            var alias = forward ? "t" : "s";
            var condition = string.Join(" AND ", forward ? to : from);

            return $$"""
                SELECT {{string.Join(", ", columns)}}
                FROM {{Table(edge)}} AS e{{frontierIndexHint}}
                LEFT JOIN {{nodes}} AS {{alias}} ON {{condition}}
                WHERE {{predicate}}
                """;
        }

        return $$"""
            SELECT {{string.Join(", ", columns)}}
            FROM {{Table(edge)}} AS e
            {{join}} {{nodes}} AS s ON {{string.Join(" AND ", from)}}
            {{join}} {{nodes}} AS t ON {{string.Join(" AND ", to)}}
            WHERE {{predicate}}
            """;

        string Table(GraphSourceDescriptor source) => source.Metadata.GetSchema() is { } schema
            ? $"{tables.Quote(schema)}.{tables.Quote(source.Metadata.GetTableName()!)}"
            : tables.Quote(source.Metadata.GetTableName()!);

        string Column(
            GraphKeyDescriptor descriptor,
            int index
        ) => tables.Quote(descriptor.Components[index].Property!.NativeFacts[0].ColumnName!);
    }
}
