namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    /// <summary>Resolves the same effective dimensions for source declarations and runtime workset columns.</summary>
    internal static (int? Length, int? Precision, int? Scale) EffectiveDimensions(
        IReadOnlyProperty property,
        RelationalTypeMapping mapping
    ) => (
        property.GetMaxLength() ?? mapping.Size,
        property.GetPrecision() ?? mapping.Precision ?? MySqlGraphIdentityFacts.TemporalPrecision(mapping),
        property.GetScale() ?? mapping.Scale);

    /// <summary>Captures qualified native column facets for both retained facts and copied adjacency columns.</summary>
    internal IEnumerable<GraphNativePropertyFacts> CaptureProperty(
        IConventionEntityType entity,
        IConventionProperty property
    ) => CapturePropertyCore(entity, property, false);

    private IEnumerable<GraphNativePropertyFacts> CapturePropertyCore(
        IConventionEntityType entity,
        IConventionProperty property,
        bool staged
    )
    {
        var mapping = Mapping(property);
        var dimensions = EffectiveDimensions(property, mapping);
        var text = HasCharacterStorage(mapping);
        var finite = FiniteTextFacet(mapping);

        foreach (var table in MySqlGraphIdentityFacts.PhysicalTables(entity))
        {
            if (property.GetColumnName(table) is not { } column)
            {
                continue;
            }

            var explicitCollation = text
                ? property.GetCollation(table)
                : null;

            var columnCharacterSet = text
                ? ColumnCharacterSet(property, table)
                : null;

            var collation = text
                ? MySqlGraphIdentityFacts.Collation(entity, property, table)
                : null;

            var characterSet = text
                ? CharacterSetForColumn(entity, table, explicitCollation, columnCharacterSet)
                : null;

            if (finite is { } facet)
            {
                if (facet.DeclaredCollation is { } declaredCollation)
                {
                    if (explicitCollation is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(explicitCollation, declaredCollation))
                    {
                        throw Unsupported("Inline and mapped finite character collations conflict.");
                    }

                    collation = declaredCollation;

                    // WHY: An explicit collation selects its actual charset; a table default
                    // from another domain must not masquerade as an observed column charset.
                    if (columnCharacterSet is null)
                    {
                        characterSet = null;
                    }
                }

                if (facet.DeclaredCharacterSet is { } declaredSet)
                {
                    if (columnCharacterSet is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(columnCharacterSet, declaredSet))
                    {
                        throw Unsupported("Inline and mapped finite character sets conflict.");
                    }

                    if (facet.DeclaredCollation is null
                        && explicitCollation is null)
                    {
                        throw Unsupported("An inline finite charset requires a qualified explicit column collation.");
                    }

                    characterSet = new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, declaredSet);
                }
            }

            yield return new GraphNativePropertyFacts(
                property.DeclaringType.Name,
                property.Name,
                table.Name,
                table.Schema,
                column,
                property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                    ?.Value as string
                ?? mapping.StoreType,
                collation,
                mapping.Converter?.ProviderClrType ?? mapping.ClrType,
                property.IsColumnNullable(table),
                dimensions.Length,
                dimensions.Precision,
                dimensions.Scale,
                property.IsUnicode() ?? mapping.IsUnicode)
            {
                CharacterSet = characterSet,
                SelectedValueConverter = mapping.Converter,
                CollationInColumnType = finite?.DeclaredCollation is not null,
                CharacterSetInColumnType = finite?.DeclaredCharacterSet is not null,
                ExpectedStagingDefaultSql = staged
                    ? MySqlGraphStageColumnPolicy.RequiredDefaultSql(mapping, property.IsColumnNullable(table))
                    : null,
            };
        }
    }

    /// <summary>Reads actual same-column charset intent, including the existing shared-column root.</summary>
    internal static string? ColumnCharacterSet(
        IConventionProperty property,
        StoreObjectIdentifier table
    )
    {
        var annotation = property.FindAnnotation(MySqlGraphIdentityFacts.CharacterSet)
            ?? property
                .FindSharedStoreObjectRootProperty(table)
                ?.FindAnnotation(MySqlGraphIdentityFacts.CharacterSet);

        if (annotation is null)
        {
            return null;
        }

        return annotation.Value as string
            ?? throw Unsupported("An explicit native column charset requires its declared string value.");
    }

    /// <summary>Retains only a charset declared at the effective collation's own or a more specific level.</summary>
    private static GraphNativeCharacterSetFacts? CharacterSetForColumn(
        IConventionEntityType entity,
        StoreObjectIdentifier table,
        string? columnCollation,
        string? columnCharacterSet
    )
    {
        if (columnCharacterSet is not null)
        {
            return new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, columnCharacterSet);
        }

        // WHY: A more specific collation selects its own native charset. Neither a model default
        // nor a charset guessed from the collation's spelling proves that column's charset.
        if (columnCollation is not null)
        {
            return null;
        }

        var tableCharacterSet = MySqlGraphIdentityFacts.TableAnnotation(
            entity.Model,
            table,
            MySqlGraphIdentityFacts.CharacterSet);

        if (tableCharacterSet is not null)
        {
            return new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, tableCharacterSet);
        }

        if (MySqlGraphIdentityFacts.TableAnnotation(
                entity.Model,
                table,
                RelationalAnnotationNames.Collation) is not null
            || MySqlGraphIdentityFacts.TableAnnotation(entity.Model, table, "Doka:MySql:Collation") is not null)
        {
            return null;
        }

        return MySqlGraphIdentityFacts.ModelCharacterSetFacts(entity.Model, typeof(string));
    }

    /// <summary>Uses one closed authority for finite literal capacity and explicit native domain tokens.</summary>
    private static MySqlFiniteTextFacet? FiniteTextFacet(
        RelationalTypeMapping mapping
    )
    {
        if (MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is not ("enum" or "set"))
        {
            return null;
        }

        if (!MySqlGraphFiniteTextFacetReader.TryRead(mapping.StoreType.AsSpan(), out var facet))
        {
            throw Unsupported("A finite character identity requires a complete qualified native literal-list shape.");
        }

        return facet;
    }

    /// <summary>Identifies physical text domains independently of their model or wire CLR type.</summary>
    private static bool HasCharacterStorage(
        RelationalTypeMapping mapping
    ) => MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is "char"
        or "varchar"
        or "tinytext"
        or "text"
        or "mediumtext"
        or "longtext"
        or "enum"
        or "set";

    private string?[] PropertyCollations(
        IConventionProperty property
    ) => property.DeclaringType is IConventionEntityType entity
        ? entity
            .Model
            .GetEntityTypes()
            .Where(owner => owner
                .GetProperties()
                .Contains(property))
            .SelectMany(owner => CaptureProperty(owner, property)
                .Select(fact => fact.Collation))
            .Distinct(StringComparer.OrdinalIgnoreCase)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    private GraphTimePrecision TimePrecision(
        GraphBoundDefinition definition
    )
    {
        GraphTimePrecision? result = null;
        var properties = definition
            .Sources
            .SelectMany(source => source.Roles)
            .Where(role => role.Kind is GraphRoleKind.ValidityStart
                or GraphRoleKind.ValidityEnd
                or GraphRoleKind.DurationStart
                or GraphRoleKind.DurationEnd
                or GraphRoleKind.DurationOrigin
                or GraphRoleKind.RecurrenceRead)
            .SelectMany(role => role.Properties)
            .Where(property => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
            .Distinct();

        foreach (var property in properties)
        {
            var mapping = Mapping(property);
            var providerType = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
            var precision = true switch
            {
                _ when providerType == typeof(DateTime)
                    && mapping.StoreTypeNameBase.ToLowerInvariant() is "datetime" or "timestamp"
                    && MySqlGraphIdentityFacts.TemporalPrecision(mapping) == 6 => GraphTimePrecision.Microseconds,
                _ when providerType == typeof(long)
                    && mapping.Converter is DateTimeToTicksConverter or DateTimeToBinaryConverter => GraphTimePrecision
                        .Ticks,
                _ => throw Unsupported(
                    "An active graph time field has no qualified lossless native precision."),
            };

            if (result is not null
                && result != precision)
            {
                throw Unsupported("Active graph time fields require a single qualified stored precision.");
            }

            result = precision;
        }

        return result ?? GraphTimePrecision.Microseconds;
    }

    private RelationalTypeMapping Mapping(
        IConventionProperty property
    ) => _typeMappings.FindMapping((IProperty)property)
        ?? throw Unsupported(
            "A selected graph source property has no native relational type mapping: "
            + property.DeclaringType.Name
            + "."
            + property.Name
            + " ("
            + property.ClrType.Name
            + ").");
}
