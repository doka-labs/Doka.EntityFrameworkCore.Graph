namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal override async Task AppendAsync(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        var role = RequireRole(table);

        if (rows.Count == 0)
        {
            return;
        }

        RequireBatchColumns(columns, rows);

        Session.Execution.Retain(rows.Count);
        _retained += rows.Count;
        var parameters = ScopeParameters();
        var payload = CompleteColumns(columns);
        var insertedColumns = PrefixColumns()
            .Concat(payload)
            .ToArray();

        var before = role.Sequence;
        _ = checked(before + rows.Count);
        var (properties, uniformNames) = UniformColumns(payload, columns.Count, rows, parameters);

        var values = RowValues(
            rows,
            columns.Count,
            before,
            payload,
            properties,
            uniformNames,
            parameters);

        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{table}} ({{
                    string.Join(", ", insertedColumns.Select(Quote))
                }}) VALUES {{values}}
                """,
                parameters,
                affected =>
                {
                    if (affected != rows.Count)
                    {
                        throw new InvalidOperationException("A native result batch changed its actual cardinality.");
                    }

                    role.Sequence = checked(before + affected);
                    role.Count = checked(role.Count + affected);
                },
                cancellationToken,
                // WHY: Avoid copying and parsing the entire multi-row VALUES list again as a stored block.
                compactCommand: rows.Count == 1)
            .ConfigureAwait(false);
    }

    private void RequireBatchColumns(
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows
    )
    {
        if (columns
                .Distinct(StringComparer.Ordinal)
                .Count()
            != columns.Count
            || columns.Any(column => Metadata.FindProperty(column) is null
                || column == "Sequence"
                || column.StartsWith('G'))
            || HasShortRow(rows, columns.Count))
        {
            throw new InvalidOperationException("A result batch must use its actual finite payload columns.");
        }
    }

    private static bool HasShortRow(
        IReadOnlyList<object?[]> rows,
        int width
    )
    {
        // WHY: Stop at the first row that cannot supply every declared payload column.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Length < width)
            {
                return true;
            }
        }

        return false;
    }

    // WHY: Column values of one row carry different CLR types; EF Core and ADO.NET exchange them as object.
    /// <summary>Binds one shared parameter for each payload column whose batch value is uniform.</summary>
    private (IProperty[] Properties, string?[] UniformNames) UniformColumns(
        string[] payload,
        int supplied,
        IReadOnlyList<object?[]> rows,
        List<MySqlGraphParameter> parameters
    )
    {
        var properties = new IProperty[payload.Length];
        var uniformNames = new string?[payload.Length];

        for (var component = 0; component < payload.Length; component++)
        {
            var property = Metadata.FindProperty(payload[component])!;
            properties[component] = property;
            var mapping = property.GetRelationalTypeMapping();
            object? uniform;
            bool reusable;

            if (component < supplied)
            {
                reusable = GraphUniformBatchColumn.TryGet(mapping, rows, component, out uniform);
            }
            else
            {
                uniform = DefaultValue(property);
                reusable = GraphUniformBatchColumn.CanReuseValue(mapping, uniform);
            }

            // WHY: Identical model scalars in one column can share their original typed input.
            // The common helper rejects custom converters and mutable/wrapper values; all
            // other cells retain their individual binding and the complete native command seal.
            if (reusable)
            {
                var name = _parameterPrefix + "u" + component.ToString(CultureInfo.InvariantCulture);
                uniformNames[component] = $$"""@{{name}}""";
                parameters.Add(new MySqlGraphParameter(name, mapping, uniform, property.IsNullable));
            }
        }

        return (properties, uniformNames);
    }

    // WHY: Column values of one row carry different CLR types; EF Core and ADO.NET exchange them as object.
    /// <summary>Binds each row's sequence and nonuniform cells; writes all tuples into one buffer.</summary>
    private string RowValues(
        IReadOnlyList<object?[]> rows,
        int supplied,
        long before,
        string[] payload,
        IProperty[] properties,
        string?[] uniformNames,
        List<MySqlGraphParameter> parameters
    )
    {
        // WHY: Only the sequence and varying cells change between tuples. Format scope placeholders
        // once per page and avoid a list, an enumerator chain and a joined string for every row.
        var values = new StringBuilder();
        var scope = string.Join(", ", GraphValues());
        var sequenceMapping = Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping();

        for (var index = 0; index < rows.Count; index++)
        {
            if (index != 0)
            {
                values.Append(", ");
            }

            values.Append('(');

            if (_installed)
            {
                values
                    .Append('@')
                    .Append(_parameterPrefix)
                    .Append("op, ");
            }

            var sequence = checked(before + index + 1);

            // WHY: Only Graph's own checked integer ordinal is SQL syntax. Never inline supplied
            // values or bypass a configured converter, including one on the sequence itself.
            if (sequenceMapping.Converter is null
                && sequenceMapping.ClrType == typeof(long))
            {
                values.Append(CultureInfo.InvariantCulture, $"{sequence}");
            }
            else
            {
                var name = _parameterPrefix + "s" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new MySqlGraphParameter(name, sequenceMapping, sequence, false));
                values
                    .Append('@')
                    .Append(name);
            }

            if (scope.Length != 0)
            {
                values
                    .Append(", ")
                    .Append(scope);
            }

            for (var component = 0; component < payload.Length; component++)
            {
                if (uniformNames[component] is { } shared)
                {
                    values
                        .Append(", ")
                        .Append(shared);

                    continue;
                }

                var name = _parameterPrefix
                    + "v"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "c"
                    + component.ToString(CultureInfo.InvariantCulture);

                values
                    .Append(", @")
                    .Append(name);

                var property = properties[component];
                var value = component < supplied
                    ? rows[index][component]
                    : DefaultValue(property);

                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        property.GetRelationalTypeMapping(),
                        value,
                        property.IsNullable));
            }

            values.Append(')');
        }

        return values.ToString();
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object DefaultValue(
        IProperty property
    ) => true switch
    {
        _ when property.ClrType.IsEnum => Enum.ToObject(property.ClrType, 0),
        _ when property.ClrType == typeof(long) => 0L,
        _ => 0,
    };
}
