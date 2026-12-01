namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphIdentityFacts
{
    internal static string? Collation(
        IReadOnlyEntityType entity,
        IReadOnlyProperty property,
        StoreObjectIdentifier table
    ) => property.GetCollation(table)
        ?? TableAnnotation(entity.Model, table, RelationalAnnotationNames.Collation)
        ?? TableAnnotation(entity.Model, table, "Doka:MySql:Collation")
        ?? entity.Model.GetCollation();

    internal static bool IsInnoDb(
        IReadOnlyModel model,
        StoreObjectIdentifier table
    ) => StringComparer.OrdinalIgnoreCase.Equals(TableAnnotation(model, table, StorageEngine), "InnoDB");

    internal static GraphNativeCharacterSetFacts? ModelCharacterSetFacts(
        IReadOnlyModel model,
        Type providerType
    ) => providerType == typeof(string)
        && model.FindAnnotation(CharacterSet)
            ?.Value is string value
            ? new GraphNativeCharacterSetFacts(CharacterSet, value)
            : null;

    /// <summary>Gets the scalar base token without changing the full mapping's signedness or other facets.</summary>
    internal static string ScalarTypeNameBase(
        RelationalTypeMapping mapping
    )
    {
        const string unsignedModifier = " unsigned";
        var name = mapping.StoreTypeNameBase.Trim();

        // WHY: EF removes parenthesized facets but preserves the trailing UNSIGNED modifier in
        // unqualified integer names. Width and DATA_TYPE use the base; sign is checked separately.
        if (name.EndsWith(unsignedModifier, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^unsignedModifier.Length]
                .TrimEnd();
        }

        return name.ToLowerInvariant();
    }

    internal static int? TemporalPrecision(
        RelationalTypeMapping mapping
    )
    {
        if (mapping.StoreTypeNameBase.ToLowerInvariant() is not ("datetime" or "timestamp" or "time"))
        {
            return null;
        }

        if (mapping.Precision is { } precision)
        {
            return precision;
        }

        var name = mapping
            .StoreType
            .AsSpan()
            .Trim();

        var opening = name.IndexOf('(');
        var closing = name.IndexOf(')');

        if (opening < 0)
        {
            return 0;
        }

        return closing > opening
            && closing == name.Length - 1
            && int.TryParse(
                name
                    .Slice(opening + 1, closing - opening - 1)
                    .Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var value)
                ? value
                : null;
    }

    internal static bool ConvertersMatch(
        ValueConverter? first,
        ValueConverter? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (not null, not null) => first.ModelClrType == second.ModelClrType
            && first.ProviderClrType == second.ProviderClrType
            && ExpressionEqualityComparer.Instance.Equals(
                first.ConvertToProviderExpression,
                second.ConvertToProviderExpression)
            && ExpressionEqualityComparer.Instance.Equals(
                first.ConvertFromProviderExpression,
                second.ConvertFromProviderExpression),
        _ => false,
    };

    internal static long? FullWidth(
        IReadOnlyList<IReadOnlyProperty> properties,
        IRelationalTypeMappingSource mappings,
        IReadOnlyDictionary<IReadOnlyProperty, int>? characterWidths = null
    )
    {
        long total = 0;

        // WHY: FullWidth keeps the existing first-match or first-failure exit while walking properties.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
        {
            var property = properties[propertyIndex];

            var mapping = mappings.FindMapping((IProperty)property);

            if (mapping is null)
            {
                return null;
            }

            var size = mapping.Size ?? DeclaredSize(mapping.StoreType);
            var characterWidth = true switch
            {
                _ when characterWidths is null => 4,
                _ when characterWidths.TryGetValue(property, out var bytes) => bytes,
                _ => (int?)null,
            };

            var width = ScalarTypeNameBase(mapping) switch
            {
                "tinyint" or "bool" or "boolean" or "year" => 1L,
                "smallint" => 2L,
                "mediumint" or "date" => 3L,
                "int" or "integer" or "float" => 4L,
                "bigint" or "double" or "datetime" or "timestamp" or "time" => 8L,
                "uuid" => 16L,
                "decimal" or "numeric" => 40L,
                "bit" => ((size ?? 64) + 7L) / 8,
                "enum" => 2L,
                "set" => 8L,
                "char" or "varchar" => size is { } length && characterWidth is { } bytesPerCharacter
                    ? checked(length * (long)bytesPerCharacter)
                    : (long?)null,
                "binary" or "varbinary" => size,
                _ => null,
            };

            if (width is null)
            {
                return null;
            }

            total = checked(total + width.Value);
        }

        return total;
    }

    /// <summary>Reads a complete positive single size facet without interpreting another SQL type grammar.</summary>
    internal static int? DeclaredSize(
        string storeType
    )
    {
        var type = storeType
            .AsSpan()
            .Trim();

        var opening = type.IndexOf('(');
        var closing = type.IndexOf(')');

        return opening >= 0
            && closing == type.Length - 1
            && int.TryParse(
                type
                    .Slice(opening + 1, closing - opening - 1)
                    .Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var size)
            && size > 0
                ? size
                : null;
    }
}
