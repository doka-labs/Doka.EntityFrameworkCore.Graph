namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns actual physical ranges and bounded scalar pages on an existing mutation frame.</summary>
/// <remarks>These handles confer neither logical participation nor proof or domain permissions.</remarks>
internal static partial class MySqlGraphPhysicalSource
{
    private const int MaximumPointGroups = 64;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Drains and closes a genuine native range before publishing any bounded-page capability.</summary>
    internal static ValueTask<Range> AcquireAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> prefix,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternative = null
    ) => Range.AcquireAsync(frame, metadata, prefix, alternative, cancellationToken);

    /// <summary>Orders the exact additional native scalars beside the unchanged decoded projection.</summary>
    internal static IReadOnlyList<IProperty> ProviderColumns(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties
    ) => properties
        .Where(property => CarrierHint(property.GetRelationalTypeMapping()) != typeof(void))
        .Concat(table.Metadata.FindPrimaryKey()!.Properties)
        .Distinct()
        .ToArray();

    private static IProperty[] Projection(
        Range range,
        IReadOnlyList<IProperty> selected
    )
    {
        var properties = selected
            .Concat(range.Table.Metadata.FindPrimaryKey()!.Properties)
            .Distinct()
            .ToArray();

        if (properties.Any(property => !range.Table.Properties.Contains(property))
            || properties
                .Select(property => property.GetColumnName(range.Table.Store))
                .Distinct(StringComparer.Ordinal)
                .Count()
            != properties.Length)
        {
            throw Invariant("A physical projection requires unambiguous actual mapped scalar columns.");
        }

        return properties;
    }

    private static Type CarrierHint(
        RelationalTypeMapping mapping
    ) => MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
    {
        "char" or "varchar" or "uuid" => typeof(string),
        "binary" or "varbinary" => (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(Guid)
            ? typeof(Guid)
            : typeof(byte[]),
        "tinyint" => typeof(long),
        "smallint" => typeof(short),
        "mediumint" or "int" or "integer" => typeof(int),
        "bigint" => typeof(long),
        "decimal" or "numeric" => typeof(decimal),
        _ => typeof(void),
    };

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static (object? Value, Type Carrier) ReadProvider(
        MySqlDataReader native,
        int ordinal,
        IProperty property,
        bool primaryKey
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var storeType = MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping);
        var isNull = native.IsDBNull(ordinal);

        if (storeType is "tinyint" && primaryKey)
        {
            // WHY: This typed CAST(column AS SIGNED) ordinal exposes values discarded by the
            // driver's Boolean adapter. The original column still feeds the unchanged model decoder.
            return (isNull
                ? null
                : native.GetInt64(ordinal), typeof(long));
        }

        if (storeType is "tinyint"
            && native.GetFieldType(ordinal) == typeof(bool))
        {
            return (null, typeof(void));
        }

        if (storeType is "char" or "varchar" or "uuid")
        {
            return (isNull
                ? null
                : native.GetString(ordinal), typeof(string));
        }

        if (storeType is "binary" or "varbinary")
        {
            if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(Guid))
            {
                return (isNull
                    ? null
                    : native.GetGuid(ordinal), typeof(Guid));
            }

            if (isNull)
            {
                return (null, typeof(byte[]));
            }

            var length = native.GetBytes(ordinal, 0, null, 0, 0);

            if (length > int.MaxValue)
            {
                throw Unsupported("The native binary coordinate exceeds the bounded scalar profile.");
            }

            var bytes = new byte[(int)length];

            if (native.GetBytes(ordinal, 0, bytes, 0, bytes.Length) != length)
            {
                throw Invariant("The actual native binary coordinate was not read completely.");
            }

            return (bytes, typeof(byte[]));
        }

        var carrier = native.GetFieldType(ordinal);

        return (isNull
            ? null
            : native.GetValue(ordinal), carrier);
    }

    internal static RelationalTypeMapping ProviderMapping(
        IProperty property,
        Type carrier
    )
    {
        var mapping = property.GetRelationalTypeMapping();

        if (!MySqlGraphIdentityFacts.PhysicalProviderSeekMapping(mapping, carrier))
        {
            throw Unsupported("The actual native scalar carrier has no qualified physical profile.");
        }

        return MySqlGraphNativeScalarMapping.Create(property, carrier);
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private static Exception? Dispose(
        MySqlGraphMutationScope frame,
        IDisposable? owner,
        Exception? primary
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        return cleanup is null
            ? primary
            : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Describes one complete physical PK and its optional native reverse alternative.</summary>
    internal sealed record PointGroup(
        IReadOnlyList<object?> Forward,
        IReadOnlyList<object?>? Reverse = null
    );
}
