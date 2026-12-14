namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Renders native column, seek and point SQL using caller-owned parameters and mapped identities.</summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    /// <summary>Formats actual scalar columns and one qualified table without exporting Host predicates.</summary>
    internal static StringBuilder SelectSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        string? delimitedIndex = null,
        bool distinct = false,
        bool forceIndex = true
    ) => SelectSqlCore(
        table,
        properties,
        null,
        null,
        delimitedIndex,
        distinct,
        forceIndex);

    /// <summary>Adds only declared mapped native comparisons to the same scalar projection.</summary>
    internal static StringBuilder SelectSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
        List<MySqlGraphParameter> parameters,
        string? delimitedIndex = null,
        bool distinct = false,
        bool forceIndex = true
    ) => SelectSqlCore(
        table,
        properties,
        comparisons,
        parameters,
        delimitedIndex,
        distinct,
        forceIndex);

    /// <summary>Projects a native match mask and reuses complete PK predicates for bounded reads.</summary>
    internal static (StringBuilder Sql, string Predicate) SelectPointSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
        List<MySqlGraphParameter> parameters,
        string? delimitedIndex = null,
        bool forceIndex = true
    )
    {
        if (groups.Count is < 1 or > 64)
        {
            throw Unsupported("A native point mask requires between one and 64 actual input groups.");
        }

        var locator = table.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unsupported("A native point group requires its complete actual primary key.");

        var predicates = new string[groups.Count];
        var masks = new string[groups.Count];

        for (var group = 0; group < groups.Count; group++)
        {
            var point = groups[group];
            var forward = Address(point.Forward);
            predicates[group] = point.Reverse is null
                ? forward
                : $$"""({{forward}} OR {{Address(point.Reverse)}})""";

            masks[group] = $$"""
                (CASE WHEN {{predicates[group]}} THEN {{
                    (1UL << group).ToString(CultureInfo.InvariantCulture)
                }} ELSE 0 END)
                """;
        }

        // WHY: Aliased inputs can select the same physical row. Native bits preserve every
        // matching input without a CLR key dictionary or one boxed Boolean per group and row.
        var sql = SelectColumnsSql(table, properties, false)
            .Append(", CAST((")
            .AppendJoin(" | ", masks)
            .Append(") AS UNSIGNED) AS __doka_matches");

        AppendProviderColumnsSql(sql, table, properties);

        return (AppendFromSql(sql, table, delimitedIndex, forceIndex), $$"""
            ({{string.Join(" OR ", predicates)}})
            """);

        string Address(
            IReadOnlyList<object?> values
        )
        {
            if (values.Count != locator.Count)
            {
                throw Unsupported("A native point alternative requires every actual primary-key coordinate.");
            }

            var components = new string[locator.Count];

            for (var index = 0; index < components.Length; index++)
            {
                if (values[index] is null)
                {
                    throw Unsupported("A native primary-key point cannot contain a null coordinate.");
                }

                var property = locator[index];
                var name = "point" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    values[index] switch
                    {
                        MySqlGraphPhysicalSource.PrefixPointInput bound => bound.Parameter(property, name),
                        MySqlGraphPhysicalSource.ProviderOperand observed => observed.Parameter(property, name),
                        _ => MySqlGraphParameter.ForComparison(
                            name,
                            property.GetRelationalTypeMapping(),
                            MySqlGraphProjection.Snapshot(property, values[index]),
                            false),
                    });

                components[index] = $$"""({{table.Column(property, "p")}} <=> @{{name}})""";
            }

            return $$"""({{string.Join(" AND ", components)}})""";
        }
    }

    private static StringBuilder SelectSqlCore(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons,
        List<MySqlGraphParameter>? parameters,
        string? delimitedIndex,
        bool distinct,
        bool forceIndex
    )
    {
        var sql = SelectColumnsSql(table, properties, distinct);

        if (comparisons is not null)
        {
            ArgumentNullException.ThrowIfNull(parameters);

            // WHY: Append comparisons SQL fragments in their current coordinate order within SelectSqlCore.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < comparisons.Count; index++)
            {
                var comparison = comparisons[index];
                var name = "comparison" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    MySqlGraphParameter.ForComparison(
                        name,
                        comparison.ExpectedProperty.GetRelationalTypeMapping(),
                        MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                        comparison.ExpectedProperty.IsNullable));

                sql
                    .Append(", (")
                    .Append(table.Column(comparison.Column, "p"))
                    .Append(" <=> @")
                    .Append(name)
                    .Append(')');
            }

            AppendProviderColumnsSql(sql, table, properties);
        }

        return AppendFromSql(sql, table, delimitedIndex, forceIndex);
    }

    private static StringBuilder SelectColumnsSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        bool distinct
    )
    {
        if (properties.Count == 0)
        {
            throw Unsupported("A native scalar page requires its actual mapped projection and complete locator.");
        }

        return new StringBuilder(
                distinct
                    ? "SELECT DISTINCT "
                    : "SELECT ")
            .AppendJoin(
                ", ",
                properties
                    .Select(property => table.Column(property, "p"))
                    .Distinct(StringComparer.Ordinal));
    }

    private static void AppendProviderColumnsSql(
        StringBuilder sql,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties
    )
    {
        var columns = MySqlGraphPhysicalSource.ProviderColumns(table, properties);
        var locator = table.Metadata.FindPrimaryKey()
            ?.Properties;

        for (var index = 0; index < columns.Count; index++)
        {
            var property = columns[index];
            var column = table.Column(property, "p");

            // WHY: Actual tinyint PK values must survive Boolean materialization. Other
            // selected fields retain their own qualified raw carrier and never inherit this cast.
            var numeric = locator?.Contains(property) is true
                && MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping()) is "tinyint";

            var raw = numeric
                ? $$"""CAST({{column}} AS SIGNED)"""
                : column;

            sql
                .Append(", ")
                .Append(raw)
                .Append(" AS __doka_raw")
                .Append(index.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static StringBuilder AppendFromSql(
        StringBuilder sql,
        MySqlGraphMutationTable table,
        string? delimitedIndex,
        bool forceIndex = true
    )
    {
        sql
            .Append(" FROM ")
            .Append(table.Address)
            .Append(" AS p");

        sql.Append(IndexHintSql(delimitedIndex, forceIndex));

        return sql;
    }

    /// <summary>Renders only the supplied delimited index under its caller's native hint policy.</summary>
    internal static string IndexHintSql(
        string? delimitedIndex,
        bool forceIndex
    ) => delimitedIndex is null
        ? string.Empty
        : $$"""
        {{
            (forceIndex
                ? " FORCE INDEX ("
                : " USE INDEX (")
        }}{{delimitedIndex}})
        """;

    /// <summary>
    /// Formats one complete native lexicographic position and independent mapped parameter snapshots.
    /// </summary>
    internal static string AfterSql(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters
    ) => AfterSqlCore(properties, values, column, parameters, indexed: false);

    /// <summary>Formats the same complete native position with EF-composed indexed argument slots.</summary>
    private static string AfterSqlRoot(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters
    ) => AfterSqlCore(properties, values, column, parameters, indexed: true);

    private static string AfterSqlCore(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters,
        bool indexed
    )
    {
        if (properties.Count == 0
            || values.Count != properties.Count)
        {
            throw Unsupported("A native position requires every actual ordered coordinate.");
        }

        var provider = values as MySqlGraphPhysicalSource.ProviderPosition;
        provider?.Require(properties);
        var sql = new StringBuilder("(");
        var names = new string[properties.Count];

        for (var index = 0; index < properties.Count; index++)
        {
            var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
            var name = "after" + ordinal;
            names[index] = indexed
                ? $$"""{{{ordinal}}}"""
                : $$"""@{{name}}""";

            parameters.Add(
                true switch
                {
                    _ when provider is not null => provider.Parameter(index, name),
                    _ when values[index] is MySqlGraphPhysicalSource.ProviderOperand observed => observed.Parameter(
                        properties[index],
                        name),
                    _ => MySqlGraphParameter.ForComparison(
                        name,
                        properties[index]
                            .GetRelationalTypeMapping(),
                        MySqlGraphProjection.Snapshot(properties[index], values[index]),
                        false),
                });

            if (index != 0)
            {
                sql.Append(" OR ");
            }

            sql.Append('(');

            for (var prefix = 0; prefix < index; prefix++)
            {
                sql
                    .Append(Column(properties[prefix]))
                    .Append(" = ")
                    .Append(names[prefix])
                    .Append(" AND ");
            }

            sql
                .Append(Column(properties[index]))
                .Append(" > ")
                .Append(names[index])
                .Append(')');
        }

        return sql
            .Append(')')
            .ToString();

        string Column(
            IProperty property
        ) => indexed
            ? MySqlGraphSourceQuery.SqlRootLiteral(column(property))
            : column(property);
    }
}
