namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    /// <summary>Captures converters and one compatible physical character domain for the family.</summary>
    private RelationalTypeMapping[] CaptureAddressMappings(
        IReadOnlyList<GraphBoundKeyComponent> members,
        out string? collation,
        out GraphNativeCharacterSetFacts? characterSet
    )
    {
        var mappings = new RelationalTypeMapping[members.Count];
        collation = null;
        characterSet = null;

        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var mapping = member.Property is { } property
                ? Mapping(property)
                : (member.NativeValue ?? CaptureLiteral(member.Literal!)).Mapping
                ?? throw Unsupported("A literal address coordinate has no actual native mapping.");

            if (mapping.Converter is { } converter)
            {
                GraphModelValidator.ValidateSelectedConverter(converter);
            }

            mappings[index] = mapping;

            if (member.Property is { DeclaringType: IConventionEntityType entity } mapped)
            {
                foreach (var facts in CaptureProperty(entity, mapped))
                {
                    if ((collation is not null
                            && facts.Collation is not null
                            && !StringComparer.OrdinalIgnoreCase.Equals(collation, facts.Collation))
                        || (characterSet is not null
                            && facts.CharacterSet is not null
                            && !StringComparer.OrdinalIgnoreCase.Equals(characterSet.Value, facts.CharacterSet.Value)))
                    {
                        throw Unsupported("A native address family requires one compatible charset/collation domain.");
                    }

                    collation ??= facts.Collation;
                    characterSet ??= facts.CharacterSet;
                }
            }
        }

        return mappings;
    }

    /// <summary>Requires one CLR, provider scalar and converter family across all coordinates.</summary>
    private static void ValidateAddressMappings(
        IReadOnlyList<GraphBoundKeyComponent> members,
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        Type providerType
    )
    {
        var storeBase = prototype.StoreTypeNameBase;

        // WHY: CaptureAddressFamily checks mappings in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < mappings.Length; index++)
        {
            var mapping = mappings[index];

            if (members[index].ClrType != members[0].ClrType
                || !StringComparer.OrdinalIgnoreCase.Equals(storeBase, mapping.StoreTypeNameBase)
                || providerType != (mapping.Converter?.ProviderClrType ?? mapping.ClrType)
                || !MySqlGraphIdentityFacts.ConvertersMatch(prototype.Converter, mapping.Converter))
            {
                throw Unsupported("A native address family changed its qualified scalar type or conversion.");
            }
        }
    }

    /// <summary>Combines the qualified native facets without narrowing any coordinate's stored domain.</summary>
    private (RelationalTypeMapping Mapping, int? Size, int? Precision, int? Scale) JoinAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        Type providerType,
        string? collation,
        GraphNativeCharacterSetFacts? characterSet
    )
    {
        var scalar = MySqlGraphIdentityFacts.ScalarTypeNameBase(prototype);

        // WHY: EF's StoreTypeNameBase drops modifiers after a parenthesized facet. Full native
        // StoreType retains UNSIGNED; a signed decimal member requires the signed union domain.
        var modifier = mappings.All(mapping => mapping
            .StoreType
            .AsSpan()
            .TrimEnd()
            .EndsWith(" unsigned", StringComparison.OrdinalIgnoreCase))
            ? " unsigned"
            : "";

        var joined = prototype;
        var size = prototype.Size;
        var precision = prototype.Precision;
        var scale = prototype.Scale;

        if (providerType != typeof(Guid)
            && scalar is "char" or "varchar" or "binary" or "varbinary")
        {
            (joined, size) = JoinSizedAddressMappings(mappings, prototype, scalar, modifier);
        }
        else if (scalar is "decimal" or "numeric" or "fixed")
        {
            (joined, precision, scale) = JoinDecimalAddressMappings(mappings, prototype, scalar, modifier);
        }
        else if (scalar is "datetime" or "timestamp" or "time")
        {
            (joined, precision) = JoinTemporalAddressMappings(mappings, prototype, scalar, modifier);
        }
        else if (scalar is "bit")
        {
            (joined, size) = JoinBitAddressMappings(mappings, prototype);
        }
        else if (scalar is "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint" or "year")
        {
            // WHY: Integer display widths do not narrow their value domain. Retain the qualified
            // scalar/sign family while removing display facets that otherwise select an arbitrary branch.
            joined = prototype.WithStoreTypeAndSize($$"""{{scalar}}{{modifier}}""", prototype.Size);
        }
        else if (scalar is "enum" or "set")
        {
            (joined, size) = JoinFiniteAddressMappings(mappings, prototype, collation, characterSet);
        }
        else if (scalar is "tinytext"
            or "text"
            or "mediumtext"
            or "longtext"
            or "tinyblob"
            or "blob"
            or "mediumblob"
            or "longblob")
        {
            throw Unsupported("A native TEXT/BLOB domain cannot form a complete unprefixed primary-key address.");
        }
        else if (mappings.Any(mapping => !StringComparer.OrdinalIgnoreCase.Equals(
            mapping.StoreType,
            prototype.StoreType)))
        {
            throw Unsupported(
                "The native address family has differing store-domain constraints: "
                + string.Join(
                    ", ",
                    mappings
                        .Select(mapping => mapping.StoreType)
                        .Distinct()));
        }

        return (joined, size, precision, scale);
    }

    private static (RelationalTypeMapping Mapping, int? Precision) JoinTemporalAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        string scalar,
        string modifier
    )
    {
        int? precision = mappings.Max(mapping => MySqlGraphIdentityFacts.TemporalPrecision(mapping)
            ?? throw Unsupported("A temporal address member has no resolved native precision."));

        var joined = prototype
            .WithPrecisionAndScale(precision, prototype.Scale)
            .WithStoreTypeAndSize(
                $$"""
                {{scalar}}({{
                    precision.Value.ToString(CultureInfo.InvariantCulture)
                }}){{modifier}}
                """,
                prototype.Size);

        return (joined, precision);
    }

    private static (RelationalTypeMapping Mapping, int? Size) JoinBitAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype
    )
    {
        int? size = mappings.Max(mapping => mapping.Size
            ?? MySqlGraphIdentityFacts.DeclaredSize(mapping.StoreType)
            ?? throw Unsupported("A BIT address member has no resolved positive native width."));

        if (size is > 64)
        {
            throw Unsupported("The complete BIT family exceeds the native maximum width of 64 bits.");
        }

        var joined = prototype.WithStoreTypeAndSize(
            $$"""bit({{size.Value.ToString(CultureInfo.InvariantCulture)}})""",
            size);

        return (joined, size);
    }

    private static (RelationalTypeMapping Mapping, int? Size) JoinFiniteAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        string? collation,
        GraphNativeCharacterSetFacts? characterSet
    )
    {
        // WHY: Whole declarations contain case-sensitive data. An ENUM union can replace
        // lettercase and a SET union can reorder values and change equality between sources.
        var different = mappings.Any(mapping => !StringComparer.Ordinal.Equals(
            mapping.StoreType,
            prototype.StoreType));

        if (!different)
        {
            return (prototype, prototype.Size);
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(characterSet?.Value, "binary")
            || StringComparer.OrdinalIgnoreCase.Equals(collation, "binary"))
        {
            throw Unsupported("A binary finite character domain requires a qualified byte/string reader.");
        }

        int? size = 1;

        // WHY: Fold the maximum finite character width, rejecting a missing facet at its original mapping
        // position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var mapping in mappings)
        {
            var facet = FiniteTextFacet(mapping)
                ?? throw Unsupported("A finite address family lost its qualified literal-list shape.");

            size = Math.Max(size.Value, facet.MaximumCharacters);
        }

        var joined = prototype.WithStoreTypeAndSize(
            $$"""
            varchar({{
                size.Value.ToString(
                    CultureInfo.InvariantCulture)
            }})
            """,
            size);

        return (joined, size);
    }

    /// <summary>Widens finite string and binary storage while preserving fixed-width source values.</summary>
    private (RelationalTypeMapping Mapping, int? Size) JoinSizedAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        string scalar,
        string modifier
    )
    {
        var joined = prototype;
        var size = prototype.Size;
        int? firstSize = null;
        var differentWidths = false;

        foreach (var mapping in mappings)
        {
            var actual = ResolveAddressFacets(mapping);
            var width = actual.Size ?? MySqlGraphIdentityFacts.DeclaredSize(actual.StoreType);

            if (width is not { } finite)
            {
                throw Unsupported("An unbounded native value cannot form a complete finite primary-key address.");
            }

            size = Math.Max(size ?? 0, finite);
            differentWidths |= firstSize is { } initial && initial != finite;
            firstSize ??= finite;
        }

        if (size is > 0)
        {
            // WHY: Widening fixed storage pads an already stored coordinate again. A variable
            // destination preserves each actual source value, including meaningful trailing bytes
            // and CHAR values under PAD_CHAR_TO_FULL_LENGTH with a NO PAD collation.
            var destination = differentWidths
                ? scalar switch
                {
                    "char" => "varchar",
                    "binary" => "varbinary",
                    _ => scalar,
                }
                : scalar;

            joined = prototype.WithStoreTypeAndSize(
                $$"""
                {{destination}}({{
                    size.Value.ToString(
                        CultureInfo.InvariantCulture)
                }}){{modifier}}
                """,
                size);
        }

        return (joined, size);
    }

    /// <summary>Preserves both the greatest integral width and greatest fractional width of a decimal family.</summary>
    private (RelationalTypeMapping Mapping, int? Precision, int? Scale) JoinDecimalAddressMappings(
        RelationalTypeMapping[] mappings,
        RelationalTypeMapping prototype,
        string scalar,
        string modifier
    )
    {
        var integral = 0;
        var fractional = 0;

        foreach (var mapping in mappings)
        {
            var actual = ResolveAddressFacets(mapping);
            var digits = actual.Precision
                ?? throw Unsupported("A decimal address member has no resolved native precision.");

            var places = actual.Scale ?? 0;
            integral = Math.Max(integral, digits - places);
            fractional = Math.Max(fractional, places);
        }

        var precision = checked(integral + fractional);
        var scale = fractional;

        if (precision > 65)
        {
            throw Unsupported(
                "The complete decimal family requires precision "
                + precision
                + ", exceeding the native DECIMAL maximum of 65 digits.");
        }

        // WHY: Max precision alone can lose integer digits when another member has more scale.
        var joined = prototype
            .WithPrecisionAndScale(precision, scale)
            .WithStoreTypeAndSize(
                $$"""
                {{scalar}}({{
                    precision.ToString(CultureInfo.InvariantCulture)
                }},{{
                    scale.ToString(CultureInfo.InvariantCulture)
                }}){{modifier}}
                """,
                prototype.Size);

        return (joined, precision, scale);
    }

    /// <summary>Resolves implicit native facets through the original provider mapping source.</summary>
    private RelationalTypeMapping ResolveAddressFacets(
        RelationalTypeMapping mapping
    )
    {
        // WHY: The provider can encode implicit defaults in StoreType while leaving mapping
        // facets null. Ask that same mapping source to resolve them; do not parse its SQL text.
        var type = mapping.Converter?.ProviderClrType ?? mapping.ClrType;

        return _typeMappings.FindMapping(type, mapping.StoreType) ?? mapping;
    }
}
