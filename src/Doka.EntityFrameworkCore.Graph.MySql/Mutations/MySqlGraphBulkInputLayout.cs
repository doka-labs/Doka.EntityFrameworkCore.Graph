namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Adds protected native MySQL column domains to the shared typed bulk input layout.</summary>
internal sealed class MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
    : GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private readonly Dictionary<GraphSourceDescriptor, MySqlGraphNativeColumnFacts.ProtectedColumns> _domains = [];
    private string[]? _columnTypes;
    private string? _columns;

    internal MySqlGraphBulkInputLayout(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool captureCorrelation
    ) : base(request, captureCorrelation) { }

    internal string Columns => _columns ?? throw Invalid("Prepare the actual typed input domains before staging.");
    internal string Names => string.Join(", ", Fields.Select(column => $$"""`{{column.Name}}`"""));

    internal async ValueTask PrepareDomainsAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var sourceFields = Fields
            .Where(column => column.Source is not null && column.Property is not null)
            .GroupBy(column => column.Source!);

        foreach (var group in sourceFields)
        {
            var properties = group
                .Select(column => column.Property!)
                .Distinct()
                .ToArray();

            _domains.Add(
                group.Key,
                await protection
                    .BulkColumnsAsync(group.Key, properties, cancellationToken)
                    .ConfigureAwait(false));
        }

        var columns = new List<string>(Fields.Count + 1)
        {
            "`ordinal` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY",
        };

        var types = new string[Fields.Count];

        for (var index = 0; index < Fields.Count; index++)
        {
            var column = Fields[index];
            var native = column is { Source: { } source, Property: { } property }
                ? _domains[source]
                    .RequireSource(protection.Frame, protection.Descriptor, source, property)
                : null;

            var type = native is not null
                ? MySqlGraphNativeColumnFacts.BulkType(native, protection.Frame, cancellationToken)
                : column.Mapping.StoreType;

            if (native is null
                && (column.Mapping.Converter?.ProviderClrType ?? column.Mapping.ClrType)
                == typeof(string))
            {
                type += " CHARACTER SET utf8mb4 COLLATE utf8mb4_bin";
            }

            types[index] = type;
            columns.Add($$"""`{{column.Name}}` {{type}} NULL DEFAULT NULL""");
        }

        _columnTypes = types;
        _columns = string.Join(", ", columns);
    }

    /// <summary>Declares each original native projection once using the already qualified scalar domains.</summary>
    internal string PhysicalColumns(
        GraphRelationalInputProjectionLayout layout
    )
    {
        var types = _columnTypes ?? throw Invalid("Prepare the native scalar domains before physical capture.");
        var columns = new string[layout.StoreTypes.Length + 1];
        columns[0] = "`ordinal` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY";

        for (var physical = 0; physical < layout.StoreTypes.Length; physical++)
        {
            var representative = Array.IndexOf(layout.Ordinals, physical);
            var type = representative >= 0
                ? types[representative]
                : layout.StoreTypes[physical];

            columns[physical + 1] = $$"""{{PhysicalColumn(physical)}} {{type}} NULL DEFAULT NULL""";
        }

        return string.Join(", ", columns);
    }

    /// <summary>Names a finite original SQL ordinal independently of source aliases and logical duplicates.</summary>
    internal static string PhysicalColumn(
        int ordinal
    ) => $$"""`p{{ordinal.ToString(CultureInfo.InvariantCulture)}}`""";

    internal void ReleaseDomains()
    {
        Exception? failure = null;

        // WHY: Release _domains.Values entries in traversal order and merge each cleanup failure before advancing.
        // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
        foreach (var domain in _domains.Values)
        {
            failure = GraphReadCleanup.Capture(domain, failure);
        }

        _domains.Clear();
        GraphReadCleanup.Throw(failure);
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal IReadOnlyList<MySqlGraphParameter> Parameters(
        object?[] values
    )
    {
        var result = new MySqlGraphParameter[Fields.Count];

        for (var index = 0; index < result.Length; index++)
        {
            result[index] = new MySqlGraphParameter(
                "input" + index.ToString(CultureInfo.InvariantCulture),
                Fields[index].Mapping,
                values[index],
                true);
        }

        return result;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal object?[] ReadNative(
        DbDataReader reader
    )
    {
        var result = new object?[Fields.Count];

        for (var index = 0; index < result.Length; index++)
        {
            result[index] = MySqlGraphValueReader.ReadValue(reader, index + 1, Fields[index].Mapping);
        }

        return result;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
