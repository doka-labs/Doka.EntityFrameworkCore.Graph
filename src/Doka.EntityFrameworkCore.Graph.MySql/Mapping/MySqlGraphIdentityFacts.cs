namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Interprets only the pinned native provider's physical identity and index facets.</summary>
internal static class MySqlGraphIdentityFacts
{
    private const string PrefixLengths = "Doka:MySql:IndexPrefixLength";
    private const string StorageEngine = "Doka:MySql:StorageEngine";

    /// <summary>Identifies the existing native table/model charset annotation consumed by address facts.</summary>
    internal const string CharacterSet = "Doka:MySql:CharSet";

    /// <summary>Qualifies native physical seek positions using the existing closed roundtrip profile.</summary>
    internal static bool PhysicalSeekRoundTrips(
        ValueConverter? converter
    ) => converter is null
        || converter.GetType() == typeof(GuidToStringConverter)
        || converter.GetType() == typeof(GuidToBytesConverter);

    /// <summary>Shares the existing native physical-address seek representation profile.</summary>
    internal static bool PhysicalSeekMapping(
        RelationalTypeMapping mapping
    ) => PhysicalSeekRoundTrips(mapping.Converter) && PhysicalSeekStoreType(mapping);

    /// <summary>Qualifies raw native positions independently of decoded model-value roundtripping.</summary>
    /// <remarks>Only genuine native page and position producers consume this raw-carrier profile.</remarks>
    internal static bool PhysicalProviderSeekMapping(
        RelationalTypeMapping mapping,
        Type actualRawCarrier
    )
    {
        var provider = Nullable.GetUnderlyingType(actualRawCarrier) ?? actualRawCarrier;

        // WHY: An arbitrary Host converter cannot prove a model roundtrip. A physical cursor
        // retains its selected native scalar before Host customization; ordinary cursors stay unchanged.
        return PhysicalSeekStoreType(mapping)
            && (provider == typeof(Guid)
                || provider == typeof(byte[])
                || (!provider.IsEnum
                    && Type.GetTypeCode(provider) is TypeCode.Boolean
                        or TypeCode.SByte
                        or TypeCode.Byte
                        or TypeCode.Int16
                        or TypeCode.UInt16
                        or TypeCode.Int32
                        or TypeCode.UInt32
                        or TypeCode.Int64
                        or TypeCode.UInt64
                        or TypeCode.Decimal
                        or TypeCode.String));
    }

    /// <summary>Checks metadata eligibility before a genuine producer qualifies its actual wire carrier.</summary>
    internal static bool PhysicalSeekStoreType(
        RelationalTypeMapping mapping
    ) => ScalarTypeNameBase(mapping) is
        "tinyint"
        or "smallint"
        or "mediumint"
        or "int"
        or "integer"
        or "bigint"
        or "decimal"
        or "numeric"
        or "char"
        or "varchar"
        or "binary"
        or "varbinary"
        or "uuid";

    internal static GraphNativeIndexFacts Index(
        IConventionEntityType entity,
        string name,
        IReadOnlyList<IConventionProperty> properties,
        IEnumerable<IConventionAnnotation> annotations,
        IRelationalTypeMappingSource mappings,
        bool unique,
        IReadOnlyList<bool>? descending,
        bool principal
    )
    {
        var prefix = false;
        var unsupported = false;
        string? reason = null;

        var configured = annotations.ToArray();

        foreach (var annotation in configured)
        {
            var compatible = annotation.Name switch
            {
                RelationalAnnotationNames.Name => true,
                RelationalAnnotationNames.Filter => annotation.Value is null,
                PrefixLengths => annotation.Value is int[] configuredLengths
                    && configuredLengths.Length == properties.Count
                    && configuredLengths.All(length => length == 0),
                "Doka:MySql:FullTextIndex"
                    or "Doka:MySql:SpatialIndex"
                    or "Doka:MySql:ApplicationTimeIndexWithoutOverlaps"
                    or "Doka:MySql:ApplicationTimeKeyWithoutOverlaps" => annotation.Value is null or false,
                _ when annotation.Name.StartsWith("Doka:Graph:", StringComparison.Ordinal) => true,

                // WHY: The native generator does not consume application documentation or ownership metadata.
                _ => !annotation.Name.StartsWith("Doka:MySql:", StringComparison.Ordinal)
                    && !annotation.Name.StartsWith("Relational:", StringComparison.Ordinal),
            };

            if (annotation is { Name: PrefixLengths, Value: int[] prefixes }
                && prefixes.Any(length => length > 0))
            {
                prefix = true;
            }

            if (!compatible)
            {
                unsupported = true;
                reason ??= "The native annotation '" + annotation.Name + "' does not prove an ordinary full-value key.";
            }
        }

        var tables = PhysicalTables(entity)
            .Where(table => properties.All(property => property.GetColumnName(table) is not null))
            .ToArray();

        var ordered = tables.Length > 0
            && tables.All(table => IsInnoDb(entity.Model, table))
            && FullWidth(properties, mappings) is <= 3072;

        if (!ordered)
        {
            reason ??= "The native engine and complete finite key width do not establish B-tree ordered access.";
        }

        return new GraphNativeIndexFacts(
            entity.Name,
            name,
            !unsupported && !prefix && ordered,
            prefix,
            unsupported,
            reason)
        {
            IsPrincipalKey = principal,
            Properties = Array.AsReadOnly(
                properties
                    .Select(property => property.Name)
                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            Descending = descending is null
                ? null
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                : Array.AsReadOnly(descending.ToArray()),
            PrefixLengths = configured.FirstOrDefault(annotation => annotation.Name == PrefixLengths)
                    ?.Value
                is int[] capturedLengths
                ? Array.AsReadOnly((int[])capturedLengths.Clone())
                : null,
            Filter = configured.FirstOrDefault(annotation => annotation.Name == RelationalAnnotationNames.Filter)
                ?.Value as string,
            IsUnique = unique,
            FullText = configured.Any(annotation => annotation is { Name: "Doka:MySql:FullTextIndex", Value: true }),
            Spatial = configured.Any(annotation => annotation is { Name: "Doka:MySql:SpatialIndex", Value: true }),
            WithoutOverlaps = configured.Any(annotation => annotation.Name is
                    "Doka:MySql:ApplicationTimeIndexWithoutOverlaps" or "Doka:MySql:ApplicationTimeKeyWithoutOverlaps"
                && annotation.Value is true),
        };
    }

    internal static IEnumerable<StoreObjectIdentifier> PhysicalTables(
        IReadOnlyEntityType entity
    )
    {
        var tables = new List<StoreObjectIdentifier>();

        for (var current = entity; current is not null; current = current.BaseType)
        {
            if (StoreObjectIdentifier.Create(current, StoreObjectType.Table) is { } primary)
            {
                tables.Add(primary);
            }

            tables.AddRange(
                current
                    .GetMappingFragments(StoreObjectType.Table)
                    .Select(fragment => fragment.StoreObject));
        }

        return tables.Distinct();
    }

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

    internal static GraphNativeCharacterSetFacts? CharacterSetFacts(
        IReadOnlyEntityType entity,
        StoreObjectIdentifier table,
        Type providerType
    )
    {
        var value = TableAnnotation(entity.Model, table, CharacterSet)
            ?? entity.Model.FindAnnotation(CharacterSet)
                ?.Value as string;

        return providerType == typeof(string) && value is not null
            ? new GraphNativeCharacterSetFacts(CharacterSet, value)
            : null;
    }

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

    /// <summary>Resolves one actual physical table's declared annotation without inheriting a model default.</summary>
    internal static string? TableAnnotation(
        IReadOnlyModel model,
        StoreObjectIdentifier table,
        string annotation
    )
    {
        var mappings = model
            .GetEntityTypes()
            .Where(entity => PhysicalTables(entity)
                .Contains(table))
            .Select(entity => new TableMapping(
                entity,
                entity
                    .GetDirectlyDerivedTypes()
                    .Any()
                    ? entity.GetMappingStrategy() != RelationalAnnotationNames.TpcMappingStrategy
                    : null,
                StoreObjectIdentifier.Create(entity, StoreObjectType.Table) == table
                && entity
                    .GetMappingFragments(StoreObjectType.Table)
                    .Any()
                    ? true
                    : null))
            .OrderByDescending(mapping => mapping.IncludesDerived)
            .ThenByDescending(mapping => mapping.SplitPrincipal)
            .ThenBy(mapping => mapping.Entity.Name, StringComparer.Ordinal)
            .ToArray();

        var entities = mappings
            .Select(mapping => mapping.Entity)
            .ToHashSet();

        IReadOnlyEntityType? principal = null;

        foreach (var mapping in mappings)
        {
            var entity = mapping.Entity;
            var key = entity.FindPrimaryKey();
            var dependent = key is not null
                && entity
                    .GetForeignKeys()
                    .Any(foreignKey => foreignKey.IsUnique
                        && foreignKey.Properties.SequenceEqual(key.Properties)
                        && foreignKey.PrincipalKey.IsPrimaryKey()
                        && !entity.IsAssignableFrom(foreignKey.PrincipalEntityType)
                        && !foreignKey.PrincipalEntityType.IsAssignableFrom(entity)
                        && entities.Contains(foreignKey.PrincipalEntityType));

            if (!dependent
                && (principal is null || entity.IsAssignableFrom(principal)))
            {
                principal = entity;
            }
        }

        // WHY: Native migration annotations follow physical-row ownership before lexical entity ordering.
        return mappings
            .OrderByDescending(mapping => ReferenceEquals(mapping.Entity, principal))
            .Select(mapping => mapping.Entity.FindAnnotation(annotation)
                ?.Value as string)
            .FirstOrDefault(value => value is not null);
    }

    private sealed record TableMapping(
        IReadOnlyEntityType Entity,
        bool? IncludesDerived,
        bool? SplitPrincipal
    );
}
