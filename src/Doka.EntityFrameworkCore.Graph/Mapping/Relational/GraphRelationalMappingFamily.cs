namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Combines already compatible scalar capacities without choosing provider equality.</summary>
internal static class GraphRelationalMappingFamily
{
    internal static RelationalTypeMapping JoinSized(
        IReadOnlyList<RelationalTypeMapping> mappings,
        string storeBase,
        string unboundedStoreType
    )
    {
        var prototype = mappings[0];
        var width = 0;

        // WHY: Keep ordered index access to qualify size facets in coordinate order before producing the common
        // mapping.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < mappings.Count; index++)
        {
            if (mappings[index].Size is not { } size
                || size < 0)
            {
                return mappings[index]
                    .WithStoreTypeAndSize(unboundedStoreType, null);
            }

            width = Math.Max(width, size);
        }

        return prototype.WithStoreTypeAndSize(
            $"{storeBase}({width.ToString(CultureInfo.InvariantCulture)})",
            width);
    }

    internal static RelationalTypeMapping JoinDecimal(
        IReadOnlyList<RelationalTypeMapping> mappings,
        string storeBase,
        int maximumPrecision,
        string? unboundedStoreType = null
    )
    {
        var integral = 0;
        var fractional = 0;

        // WHY: Keep ordered index access to qualify decimal facets in coordinate order before producing the common
        // mapping.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < mappings.Count; index++)
        {
            if (mappings[index].Precision is not { } digits)
            {
                return unboundedStoreType is not null
                    ? mappings[index]
                        .WithStoreTypeAndSize(unboundedStoreType, null)
                    : throw Unsupported("A decimal address requires its resolved native precision.");
            }

            var scale = mappings[index].Scale ?? 0;
            integral = Math.Max(integral, digits - scale);
            fractional = Math.Max(fractional, scale);
        }

        var precision = checked(integral + fractional);

        if (precision > maximumPrecision)
        {
            throw Unsupported("The complete decimal coordinate family exceeds native precision capacity.");
        }

        return mappings[0]
            .WithPrecisionAndScale(precision, fractional)
            .WithStoreTypeAndSize(
                $"{storeBase}({precision.ToString(
                    CultureInfo.InvariantCulture)},{fractional.ToString(CultureInfo.InvariantCulture)})",
                mappings[0].Size);
    }

    internal static RelationalTypeMapping RequireIdenticalStoreTypes(
        IReadOnlyList<RelationalTypeMapping> mappings
    )
    {
        for (var index = 1; index < mappings.Count; index++)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(mappings[0].StoreType, mappings[index].StoreType))
            {
                throw Unsupported("A native address family requires compatible complete scalar domains.");
            }
        }

        return mappings[0];
    }

    internal static string RequireSameStoreBase(
        IReadOnlyList<RelationalTypeMapping> mappings
    )
    {
        var storeBase = mappings[0].StoreTypeNameBase;

        for (var index = 1; index < mappings.Count; index++)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(storeBase, mappings[index].StoreTypeNameBase))
            {
                throw Unsupported("A native address family cannot change its physical equality type.");
            }
        }

        return storeBase.ToLowerInvariant();
    }

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
