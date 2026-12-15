namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds qualified native range and bounded page SQL from actual mapped operands.</summary>
internal sealed partial class MySqlGraphNativeProtectionRead
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildRead(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues,
        Comparison? comparison,
        MySqlGraphNativeProtectionRead? prefixOwner = null,
        IReadOnlyList<Comparison>? comparisons = null,
        bool forceIndex = true
    )
    {
        List<MySqlGraphParameter> parameters = [];
        var selected = Snapshot(values);
        var predicate = table.Match(selected, parameters);
        Dictionary<IProperty, object?>? alternative = null;

        if (alternativeValues is not null)
        {
            alternative = Snapshot(alternativeValues);
            predicate = $$"""({{predicate}}) OR ({{table.Match(alternative, parameters)}})""";
        }

        prefixOwner?.PrepareNativePrefix(selected, alternative, parameters);

        var columns = projection is null
            ? "1"
            : string.Join(", ", projection.Select(property => table.Column(property)));

        if (projection is { Count: 0 })
        {
            throw Invariant("A native protection projection must contain mapped columns or use the constant form.");
        }

        if (comparison is not null)
        {
            parameters.Add(
                MySqlGraphParameter.ForComparison(
                    "expected",
                    comparison.ExpectedProperty.GetRelationalTypeMapping(),
                    MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                    comparison.ExpectedProperty.IsNullable));

            columns += $$""", ({{table.Column(comparison.Column)}} <=> @expected)""";
        }

        if (comparisons is { Count: > 0 })
        {
            columns = AppendComparisons(table, columns, comparisons, parameters);
        }

        var index = forcedIndex is null
            ? null
            : scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(forcedIndex);

        var columnsSql = prefixOwner is { _countedRange: true }
            ? "COUNT(*)"
            : columns;

        var addressSql = table.Address;
        var indexHintSql = MySqlGraphWriterSourceQuery.IndexHintSql(index, forceIndex);
        var predicateSql = predicate;
        var limitSql = prefixOwner?._journal is null
            ? string.Empty
            : " LIMIT 1";

        var lockingSql = locking is MySqlGraphWriterLock.Update
            ? " FOR UPDATE"
            : " LOCK IN SHARE MODE";

        var sql = $$"""
            SELECT {{columnsSql}} FROM {{addressSql}}{{indexHintSql}} WHERE {{predicateSql}}{{limitSql}}{{lockingSql}}
            """;

        return (sql, parameters);
    }

    // WHY: Comparison operands carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static string AppendComparisons(
        MySqlGraphMutationTable table,
        string columns,
        IReadOnlyList<Comparison> comparisons,
        List<MySqlGraphParameter> parameters
    )
    {
        var comparedColumns = new StringBuilder(columns);

        // WHY: Append comparisons SQL fragments in their current coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < comparisons.Count; position++)
        {
            var item = comparisons[position];

            if (!table.Properties.Contains(item.Column)
                || !ReferenceEquals(item.ExpectedProperty.DeclaringType.Model, table.Metadata.Model))
            {
                throw Invariant("A native comparison requires actual mapped table and expected properties.");
            }

            var name = "comparison" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                MySqlGraphParameter.ForComparison(
                    name,
                    item.ExpectedProperty.GetRelationalTypeMapping(),
                    MySqlGraphProjection.Snapshot(item.ExpectedProperty, item.Value),
                    item.ExpectedProperty.IsNullable));

            comparedColumns
                .Append(", (")
                .Append(table.Column(item.Column))
                .Append(" <=> @")
                .Append(name)
                .Append(')');
        }

        return comparedColumns.ToString();
    }

    private static void ValidatePage(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        IReadOnlyList<IProperty> locator,

        // WHY: A native page requires a positive row bound.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int maximum
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

        if (projection.Count == 0
            || locator.Count == 0
            || !locator.SequenceEqual(
                table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? [])
            || projection.Any(property => !table.Properties.Contains(property)))
        {
            throw Invariant("A native physical page requires actual mapped columns and a complete locator.");
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildPageSql(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        string predicate,
        List<MySqlGraphParameter> parameters,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        IReadOnlyList<Comparison>? comparisons,
        MySqlGraphPhysicalSource.Page? upper = null,
        bool forceIndex = true
    )
    {
        var index = scope
            .Lease
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(forcedIndex);

        RequireComparisons(table, comparisons);

        var sql = MySqlGraphWriterSourceQuery.SelectSql(
            table,
            projection,
            comparisons ?? [],
            parameters,
            index,
            forceIndex: forceIndex);

        sql
            .Append(" WHERE (")
            .Append(predicate)
            .Append(')');

        if (table.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            // WHY: A selected leaf uses only its intrinsic EF type identity. The initial range
            // remains unfiltered so moves into that leaf stay covered by the acquired native locks.
            var intrinsic = new Dictionary<IProperty, object?>
            {
                [discriminator] = MySqlGraphProjection.Snapshot(
                    discriminator,
                    table.Metadata.GetDiscriminatorValue()),
            };

            sql
                .Append(" AND (")
                .Append(table.Match(intrinsic, parameters, "p"))
                .Append(')');
        }

        if (after is not null)
        {
            sql
                .Append(" AND ")
                .Append(
                    MySqlGraphWriterSourceQuery.AfterSql(
                        locator,
                        after,
                        property => table.LocatorColumn(property, "p"),
                        parameters));
        }

        if (upper is not null)
        {
            return BuildBoundedPageSql(
                scope,
                table,
                sql,
                parameters,
                locator,
                upper,
                maximum);
        }

        sql
            .Append(" ORDER BY ")
            .AppendJoin(", ", locator.Select(property => table.LocatorColumn(property, "p")))
            .Append(" LIMIT ")
            .Append(maximum.ToString(CultureInfo.InvariantCulture))
            .Append(" FOR UPDATE");

        return (sql.ToString(), parameters);
    }

    /// <summary>Checks declared comparison operands before adding any native page parameters.</summary>
    private static void RequireComparisons(
        MySqlGraphMutationTable table,
        IReadOnlyList<Comparison>? comparisons
    )
    {
        if (comparisons is not null)
        {
            // WHY: BuildPageSql checks comparisons in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var position = 0; position < comparisons.Count; position++)
            {
                var comparison = comparisons[position];

                if (!table.Properties.Contains(comparison.Column)
                    || !ReferenceEquals(comparison.ExpectedProperty.DeclaringType.Model, table.Metadata.Model))
                {
                    throw Invariant("A physical comparison requires actual mapped native model properties.");
                }
            }
        }
    }

    /// <summary>Combines a strict owned interval and its exact upper point without locking the next scope.</summary>
    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildBoundedPageSql(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        StringBuilder sql,
        List<MySqlGraphParameter> parameters,
        IReadOnlyList<IProperty> locator,
        MySqlGraphPhysicalSource.Page upper,
        int maximum
    )
    {
        upper.RequireMaximum(scope, table);
        var names = new string[locator.Count];
        var before = new string[locator.Count];
        var equal = new string[locator.Count];

        for (var position = 0; position < locator.Count; position++)
        {
            var property = locator[position];
            var name = "upper" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                upper
                    .ReadProviderOperand(0, property)
                    .Parameter(property, name));

            names[position] = $$"""@{{name}}""";
            equal[position] = $$"""{{table.LocatorColumn(property, "p")}} = {{names[position]}}""";
            before[position] = $$"""
                ({{
                    string.Join(
                        " AND ",
                        equal
                            .Take(position)
                            .Append(
                                $$"""{{table.LocatorColumn(property, "p")}} < {{names[position]}}"""))
                }})
                """;
        }

        var selected = sql.ToString();
        var strict = $$"""
            {{selected}} AND ({{string.Join(" OR ", before)}}) ORDER BY {{
                string.Join(", ", locator.Select(property => table.LocatorColumn(property, "p")))
            }} LIMIT {{
                maximum.ToString(CultureInfo.InvariantCulture)
            }} FOR UPDATE
            """;

        var point = $$"""{{selected}} AND ({{string.Join(" AND ", equal)}}) FOR UPDATE""";

        // WHY: An open suffix can lock the next graph's first parent. The strict interval
        // stops at an actual owned row; its separate exact point preserves that final row.
        return ($$"""
            SELECT `bounded`.* FROM (({{strict}}) UNION ALL ({{point}})) AS `bounded` ORDER BY {{
                string.Join(", ", locator.Select(property => table.LocatorColumn(property, "bounded")))
            }}
             LIMIT {{
                 maximum.ToString(CultureInfo.InvariantCulture)
             }}
            """, parameters);
    }
}
