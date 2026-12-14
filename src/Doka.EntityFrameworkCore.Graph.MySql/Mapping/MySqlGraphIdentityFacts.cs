namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Interprets only the pinned native provider's physical identity and index facets.</summary>
internal static partial class MySqlGraphIdentityFacts
{
    private const string PrefixLengths = "Doka:MySql:IndexPrefixLength";
    private const string StorageEngine = "Doka:MySql:StorageEngine";

    /// <summary>Identifies the existing native table/model charset annotation consumed by address facts.</summary>
    internal const string CharacterSet = "Doka:MySql:CharSet";

    /// <summary>Checks whether the physical table can contain rows outside this EF type.</summary>

    // WHY: An incomplete root still filters unknown discriminator values without any mapped subtypes.
    internal static bool HasTypeRestriction(
        IEntityType metadata
    ) => metadata.BaseType is not null
        || !metadata.GetIsDiscriminatorMappingComplete()
        || metadata
            .GetDerivedTypes()
            .Any();

    /// <summary>Proves that reading a physical table preserves the Host source's membership.</summary>
    internal static bool IsPlainHostSource(
        GraphSourceDescriptor source
    )
    {
        var metadata = source.Metadata;

        if (source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter)
            || HasTypeRestriction(metadata)
            || metadata.IsOwned()
            || metadata.GetDeclaredQueryFilters()
                .Count
            != 0
            || metadata.GetSqlQuery() is not null
            || metadata.GetViewName() is not null)
        {
            return false;
        }

        var tables = metadata
            .GetTableMappings()
            .ToArray();

        return tables.Length == 1
            && tables[0]
                .Table
                .EntityTypeMappings
                .Count()
            == 1;
    }

    /// <summary>Qualifies native physical seek positions using the existing closed roundtrip profile.</summary>
    private static bool PhysicalSeekRoundTrips(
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

        if (!PhysicalSeekStoreType(mapping))
        {
            // WHY: These carriers are qualified only for physical rows captured before Host conversion.
            // A decoded ordinary position still needs the stronger model roundtrip contract.
            return PhysicalLocatorCarrier(mapping) == provider;
        }

        // WHY: An arbitrary Host converter cannot prove a model roundtrip. A physical cursor
        // retains its selected native scalar before Host customization; ordinary cursors stay unchanged.
        return provider == typeof(Guid)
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
                    or TypeCode.String);
    }

    /// <summary>Checks locator metadata before the actual wire type is known.</summary>
    internal static bool IsPhysicalLocator(
        RelationalTypeMapping mapping
    ) => PhysicalSeekStoreType(mapping) || PhysicalLocatorCarrier(mapping) is not null;

    /// <summary>Gets the wire type for an additional native locator, without widening payload projections.</summary>
    private static Type? PhysicalLocatorCarrier(
        RelationalTypeMapping mapping
    ) => ScalarTypeNameBase(mapping) switch
    {
        "datetime" or "date" => typeof(DateTime),
        "time" => typeof(TimeSpan),
        "bit" => typeof(ulong),
        "year" => typeof(int),
        "float" => typeof(float),
        "double" => typeof(double),
        "enum" or "set" => typeof(string),
        _ => null,
    };

    /// <summary>Identifies locators ordered by stored ordinal or mask but transported as labels.</summary>
    internal static bool UsesLabelOrder(
        IProperty property
    )
    {
        var type = property.GetRelationalTypeMapping()
            .StoreTypeNameBase;

        return type.Equals("enum", StringComparison.OrdinalIgnoreCase)
            || type.Equals("set", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Keeps native ordering and string-parameter comparisons in the same label domain.</summary>
    internal static string LocatorSql(
        IProperty property,
        string column
    )
    {
        // WHY: ORDER BY on ENUM/SET uses declaration order, while comparisons with the observed
        // string use label order. A descending maximum and every page must use the same collation.
        return UsesLabelOrder(property)
            ? $$"""CONCAT({{column}})"""
            : column;
    }

    /// <summary>Checks metadata eligibility before a genuine producer qualifies its actual wire carrier.</summary>
    private static bool PhysicalSeekStoreType(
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
        List<StoreObjectIdentifier> tables = [];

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
