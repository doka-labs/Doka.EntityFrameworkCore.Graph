namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a native scalar order whose managed implementation has been qualified.</summary>
internal enum GraphNodeIndexOrderKind
{
    Unsupported,
    Scalar,
    PostgreSqlFloatingPoint,
    Binary,
    SqlServerBinary,
    CanonicalGuid,
    SqlServerGuid,
    SqliteBinaryUtf8,
    SqliteBinaryUtf16LittleEndian,
    SqliteBinaryUtf16BigEndian,
    SqliteNoCase,
    SqliteRightTrim,
    CanonicalText,
}

/// <summary>Retains the native facts needed to select SQL ordering or a proven managed scalar comparison.</summary>
internal sealed record GraphNodeIndexOrderComponent(
    int Index,
    Type ProviderType,
    string? StoreType,
    string? Collation,
    GraphNodeIndexOrderKind Kind,
    GraphSupport Support
);

/// <summary>Shares native order qualification without opening connections or capturing Host entities.</summary>
internal static partial class GraphNodeIndexKeyOrder
{
    /// <summary>Reports whether every native component has a matching managed order implementation.</summary>
    internal static GraphSupport Inspect(
        GraphKeyDescriptor key,
        bool descending,
        GraphNodeIndexNullOrder nullOrder,
        string providerName,
        string? sqliteEncoding = null
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);

        if (nullOrder is not (GraphNodeIndexNullOrder.Unspecified
            or GraphNodeIndexNullOrder.First
            or GraphNodeIndexNullOrder.Last))
        {
            throw new ArgumentOutOfRangeException(nameof(nullOrder));
        }

        var components = Describe(key, providerName, sqliteEncoding);
        var native = InspectNative(key, providerName);

        if (native.Status is not GraphSupportStatus.Supported)
        {
            return native;
        }

        if (nullOrder is GraphNodeIndexNullOrder.Unspecified
            && key.Components.Any(component => component.Property?.IsNullable is true
                || Nullable.GetUnderlyingType(component.ClrType) is not null))
        {
            return new GraphSupport(GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NodeIndexNullOrderRequired")]);
        }

        // WHY: The declared component order also defines which unsupported native facet is reported first.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < components.Count; index++)
        {
            if (components[index].Support.Status is not GraphSupportStatus.Supported)
            {
                return components[index].Support;
            }
        }

        return GraphSupport.Supported;
    }

    /// <summary>Captures converter-selected provider types and native metadata for each ordered component.</summary>
    internal static IReadOnlyList<GraphNodeIndexOrderComponent> Describe(
        GraphKeyDescriptor key,
        string providerName,
        string? sqliteEncoding = null
    )
    {
        var result = new GraphNodeIndexOrderComponent[key.Components.Count];

        // WHY: Canonical path order must survive both managed lexicographic comparison and SQL projection.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = Describe(key.Components[index], providerName, sqliteEncoding);
        }

        return Array.AsReadOnly(result);
    }

    private static GraphNodeIndexOrderComponent Describe(
        GraphKeyComponentDescriptor component,
        string providerName,
        string? sqliteEncoding
    )
    {
        var type = component.Converter?.ProviderClrType ?? component.ClrType;
        type = Nullable.GetUnderlyingType(type) ?? type;
        var mapping = component.NativeMapping;
        var store = mapping?.StoreTypeNameBase.ToLowerInvariant();
        var facts = component.Property?.NativeFacts;
        var collation = facts is { Count: > 0 }
            ? facts[0].Collation
            : component.NativeValue?.Collation;

        var kind = GraphNodeIndexOrderKind.Unsupported;
        string? reason = null;
        var status = GraphSupportStatus.Unsupported;
        var sqlite = providerName is "Microsoft.EntityFrameworkCore.Sqlite";
        var postgres = providerName is "Npgsql.EntityFrameworkCore.PostgreSQL";
        var sqlServer = providerName is "Microsoft.EntityFrameworkCore.SqlServer";
        var mysql = providerName is "Doka.EntityFrameworkCore.MySql";

        // WHY: SQLite defines undeclared column/expression collation as BINARY, not an inherited database default.
        if (sqlite && string.IsNullOrWhiteSpace(collation))
        {
            collation = "BINARY";
        }

        if (!sqlite
            && !postgres
            && !sqlServer
            && !mysql)
        {
            reason = "NodeIndexProviderOrderUnsupported";
        }
        else if (facts is { Count: > 1 }
            && facts.Any(fact => !string.Equals(fact.Collation, facts[0].Collation, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(fact.ColumnType, facts[0].ColumnType, StringComparison.OrdinalIgnoreCase)))
        {
            reason = "NodeIndexNativeOrderConflict";
        }
        else if (type == typeof(string))
        {
            kind = (sqlite, collation?.ToUpperInvariant()) switch
            {
                (true, "NOCASE") => GraphNodeIndexOrderKind.SqliteNoCase,
                (true, "RTRIM") => GraphNodeIndexOrderKind.SqliteRightTrim,
                (true, "BINARY") => sqliteEncoding?.ToUpperInvariant() switch
                {
                    "UTF-8" => GraphNodeIndexOrderKind.SqliteBinaryUtf8,
                    "UTF-16LE" => GraphNodeIndexOrderKind.SqliteBinaryUtf16LittleEndian,
                    "UTF-16BE" => GraphNodeIndexOrderKind.SqliteBinaryUtf16BigEndian,
                    _ => GraphNodeIndexOrderKind.Unsupported,
                },
                _ => GraphNodeIndexOrderKind.Unsupported,
            };

            if (kind is GraphNodeIndexOrderKind.Unsupported)
            {
                reason = sqlite && collation is "BINARY"
                    ? "NodeIndexTextEncodingRequired"
                    : string.IsNullOrWhiteSpace(collation)
                        ? "NodeIndexNativeTextCollationRequired"
                        : "NodeIndexNativeTextOrderUnsupported";

                status = reason is "NodeIndexTextEncodingRequired"
                    ? GraphSupportStatus.Conditional
                    : string.IsNullOrWhiteSpace(collation)
                        ? GraphSupportStatus.Undetermined
                        : GraphSupportStatus.Unsupported;
            }
        }
        else if (type == typeof(Guid))
        {
            kind = (postgres, sqlServer, sqlite, store) switch
            {
                (true, _, _, "uuid") => GraphNodeIndexOrderKind.CanonicalGuid,
                (_, true, _, "uniqueidentifier") => GraphNodeIndexOrderKind.SqlServerGuid,
                (_, _, true, "text") => GraphNodeIndexOrderKind.CanonicalGuid,
                _ => GraphNodeIndexOrderKind.Unsupported,
            };

            reason = kind is GraphNodeIndexOrderKind.Unsupported
                ? "NodeIndexGuidStorageOrderRequired"
                : null;

            status = GraphSupportStatus.Undetermined;
        }
        else if (type == typeof(byte[]))
        {
            kind = (store, sqlServer) switch
            {
                ("varbinary" or "binary", true) => GraphNodeIndexOrderKind.SqlServerBinary,
                ("blob" or "bytea" or "varbinary" or "binary" or "longblob" or "mediumblob" or "tinyblob", false)
                    => GraphNodeIndexOrderKind.Binary,
                _ => GraphNodeIndexOrderKind.Unsupported,
            };
        }
        else if (IsNumeric(type)
            || type == typeof(bool)
            || type.IsEnum)
        {
            var nativeNumeric = store is "integer"
                or "int"
                or "bigint"
                or "smallint"
                or "tinyint"
                or "mediumint"
                or "bit"
                or "boolean"
                or "bool"
                or "real"
                or "float"
                or "double"
                or "double precision"
                or "decimal"
                or "numeric"
                or "money"
                or "smallmoney"
                or "int unsigned"
                or "bigint unsigned"
                or "smallint unsigned"
                or "tinyint unsigned"
                or "mediumint unsigned"
                or "decimal unsigned";

            // WHY: EF SQLite 10 uses its exact EF_DECIMAL ordering even though decimal values use TEXT storage.
            if (nativeNumeric || (sqlite && type == typeof(decimal) && store is "text"))
            {
                kind = postgres && (type == typeof(float) || type == typeof(double))
                    ? GraphNodeIndexOrderKind.PostgreSqlFloatingPoint
                    : GraphNodeIndexOrderKind.Scalar;
            }
        }
        else if (type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(DateOnly)
            || type == typeof(TimeOnly)
            || type == typeof(TimeSpan))
        {
            var nativeTime = store is "date"
                or "datetime"
                or "datetime2"
                or "smalldatetime"
                or "timestamp"
                or "timestamp without time zone"
                or "timestamp with time zone"
                or "timestamptz"
                or "datetimeoffset"
                or "time"
                or "time without time zone"
                or "interval";

            // WHY: SQLite's fixed ASCII date/clock forms preserve order; offset and signed-duration text do not.
            if (nativeTime
                || (sqlite
                    && store is "text"
                    && (type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(TimeOnly))))
            {
                kind = GraphNodeIndexOrderKind.Scalar;
            }
        }

        var support = kind is GraphNodeIndexOrderKind.Unsupported
            ? new GraphSupport(status, [new GraphSupportRequirement(reason ?? "NodeIndexNativeScalarOrderUnsupported")])
            : GraphSupport.Supported;

        return new GraphNodeIndexOrderComponent(component.Index, type, mapping?.StoreType, collation, kind, support);
    }

    private static bool IsNumeric(
        Type type
    ) => type == typeof(sbyte)
        || type == typeof(byte)
        || type == typeof(short)
        || type == typeof(ushort)
        || type == typeof(int)
        || type == typeof(uint)
        || type == typeof(long)
        || type == typeof(ulong)
        || type == typeof(float)
        || type == typeof(double)
        || type == typeof(decimal);

    private static bool IsIdentityScalar(
        Type type
    )
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        return IsNumeric(type)
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(byte[])
            || type == typeof(char)
            || type == typeof(bool)
            || type == typeof(Guid)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(DateOnly)
            || type == typeof(TimeOnly)
            || type == typeof(TimeSpan);
    }
}
