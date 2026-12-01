namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Stages a bounded charged projection; native domains govern later distinct.</summary>
    internal override async Task AppendAsync(
        string address,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        Require(address);

        if (rows.Count == 0)
        {
            return;
        }

        if (columns
                .Distinct(StringComparer.Ordinal)
                .Count()
            != columns.Count
            || columns.Any(column => Metadata.FindProperty(column) is null
                || column == "Sequence"
                || column.StartsWith('G'))
            || rows.Any(row => row.Length < columns.Count))
        {
            throw new InvalidOperationException("A result batch must match its actual finite payload columns.");
        }

        _session.Validate(_execution, cancellationToken);
        var payload = CompleteColumns(columns);
        var limit = _dialect.MaximumParameters(_session);
        var scopeCount = ScopeParameters()
            .Count;

        var maximumRows = limit > scopeCount
            ? (limit - scopeCount) / (payload.Length + 1)
            : 0;

        if (maximumRows <= 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "One complete native result row exceeds the qualified workspace parameter capacity.");
        }

        for (var offset = 0; offset < rows.Count;)
        {
            var count = Math.Min(maximumRows, rows.Count - offset);
            await AppendChunkAsync(
                    address,
                    columns,
                    payload,
                    rows,
                    offset,
                    count,
                    cancellationToken)
                .ConfigureAwait(false);

            offset += count;
        }
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Preserves exact row attribution while respecting the actual native command parameter limit.</summary>
    private async Task AppendChunkAsync(
        string address,
        IReadOnlyList<string> columns,
        string[] payload,
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        var role = Require(address);
        _execution.Retain(count);
        _retained = checked(_retained + count);
        var parameters = ScopeParameters();
        var names = PrefixColumns()
            .Concat(payload)
            .ToArray();

        var before = role.Sequence;
        _ = checked(before + count);
        var (properties, uniformNames) = UniformColumns(payload, columns.Count, rows, offset, count, parameters);

        var values = RowValues(
            payload,
            columns.Count,
            rows,
            offset,
            count,
            before,
            properties,
            uniformNames,
            parameters);

        await ExecuteAsync(
                $$"""
                INSERT INTO {{address}} ({{string.Join(", ", names.Select(Quote))}})
                VALUES {{string.Join(", ", values)}}
                """,
                parameters,
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The native result append did not preserve its exact cardinality.");
                    }

                    role.Sequence = checked(before + affected);
                    role.Count = checked(role.Count + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Column values of one row carry different CLR types; EF Core and ADO.NET exchange them as object.
    /// <summary>Binds one shared parameter for each payload column whose chunk value is uniform.</summary>
    private (IProperty[] Properties, string?[] UniformNames) UniformColumns(
        string[] payload,
        int supplied,
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        List<GraphRelationalWorkspaceParameter> parameters
    )
    {
        var properties = new IProperty[payload.Length];
        var uniformNames = new string?[payload.Length];

        for (var component = 0; component < payload.Length; component++)
        {
            var property = Metadata.FindProperty(payload[component])!;
            properties[component] = property;
            object? uniform;
            bool reusable;

            if (component < supplied)
            {
                reusable = GraphUniformBatchColumn.TryGet(
                    property.GetRelationalTypeMapping(),
                    rows,
                    offset,
                    count,
                    component,
                    out uniform);
            }
            else
            {
                uniform = DefaultValue(property);
                reusable = GraphUniformBatchColumn.CanReuseValue(property.GetRelationalTypeMapping(), uniform);
            }

            if (reusable)
            {
                // WHY: Reuse stays inside this one typed column and command chunk. Each
                // resulting parameter still follows the complete native binding/validation path.
                var name = "u" + component.ToString(CultureInfo.InvariantCulture);
                parameters.Add(Parameter(name, property.Name, uniform));
                uniformNames[component] = $$"""@{{_parameterPrefix}}{{name}}""";
            }
        }

        return (properties, uniformNames);
    }

    // WHY: Column values of one row carry different CLR types; EF Core and ADO.NET exchange them as object.
    /// <summary>Binds each row's sequence and nonuniform cells; returns one VALUES tuple per row.</summary>
    private string[] RowValues(
        string[] payload,
        int supplied,
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        long before,
        IProperty[] properties,
        string?[] uniformNames,
        List<GraphRelationalWorkspaceParameter> parameters
    )
    {
        var values = new string[count];

        for (var index = 0; index < count; index++)
        {
            var sequence = "s" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(Parameter(sequence, "Sequence", checked(before + index + 1)));
            var tuple = PrefixValues($$"""@{{_parameterPrefix}}{{sequence}}""")
                .ToList();

            for (var component = 0; component < payload.Length; component++)
            {
                if (uniformNames[component] is { } uniformName)
                {
                    tuple.Add(uniformName);

                    continue;
                }

                var name = "v"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "c"
                    + component.ToString(CultureInfo.InvariantCulture);

                tuple.Add($$"""@{{_parameterPrefix}}{{name}}""");
                var property = properties[component];
                var value = component < supplied
                    ? rows[offset + index][component]
                    : DefaultValue(property);

                parameters.Add(Parameter(name, property.Name, value));
            }

            values[index] = $$"""({{string.Join(", ", tuple)}})""";
        }

        return values;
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
