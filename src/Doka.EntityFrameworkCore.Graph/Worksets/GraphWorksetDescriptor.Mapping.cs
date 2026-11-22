namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    private static void ValidateAddressField(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IProperty origin,
        IProperty carrier,
        ITypeMappingSource? mappings
    )
    {
        if (StoreObjectIdentifier.Create(source.Metadata, StoreObjectType.Table) is not { } table)
        {
            throw Invalid("A physical address carrier has no actual source table.");
        }

        var facts = definition.NativeFacts?.Properties.SingleOrDefault(candidate =>
            candidate.EntityName == origin.DeclaringType.Name
            && candidate.PropertyName == origin.Name
            && candidate.TableName == table.Name
            && candidate.Schema == table.Schema);

        if (!source
                .Metadata
                .GetProperties()
                .Contains(origin)
            || facts is null
            || origin.GetColumnName(table) != facts.ColumnName
            || carrier.GetColumnName() != carrier.Name
            || carrier.ClrType != AddressCarrierType(origin, facts.IsNullable)
            || carrier.IsNullable != facts.IsNullable)
        {
            throw Invalid("A physical address carrier lost its exact native source, type or NULL contract.");
        }

        var expected = AddressMapping(origin, mappings);
        var actual = AddressMapping(carrier, mappings);
        var columnType = origin.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? expected.StoreType;

        if (columnType != facts.ColumnType
            || (actual.Converter?.ProviderClrType ?? actual.ClrType) != facts.ProviderClrType)
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }

        ValidateCopiedMapping(origin, carrier, expected, actual);

        // WHY: EF removes runtime collation annotations. The source's retained physical facts
        // still govern native equality; rich metadata is checked before that stripping boundary.
        // WHY: GetColumnType can return a cached mapping's earlier store type after an explicit
        // declaration changes. Inline-facet proof belongs to the current declaration, not that cache.
        var carrierDeclaration = carrier.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? actual.StoreType;

        var sameDeclaration = StringComparer.Ordinal.Equals(carrierDeclaration, facts.ColumnType);

        if (carrier.DeclaringType.Model is not RuntimeModel
            && !StringComparer.OrdinalIgnoreCase.Equals(carrier.GetCollation(), facts.Collation)
            && !(facts.CollationInColumnType && sameDeclaration && carrier.GetCollation() is null))
        {
            throw Invalid("A physical address carrier differs from its qualified native source collation.");
        }

        if (carrier.DeclaringType.Model is not RuntimeModel)
        {
            var characterSets = carrier
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .ToArray();

            // WHY: Native qualification can prove a facet inside the exact retained declaration.
            // An absent extra EF facet is valid only with that proof and byte-identical copied type.
            var inlineCharacterSet = facts.CharacterSetInColumnType && sameDeclaration && characterSets.Length == 0;

            if (facts.CharacterSet is { } characterSet
                ? !inlineCharacterSet
                && (characterSets.Length != 1
                    || characterSets[0].Name != characterSet.AnnotationName
                    || characterSets[0].Value is not string value
                    || !StringComparer.OrdinalIgnoreCase.Equals(value, characterSet.Value))
                : characterSets.Length != 0)
            {
                throw Invalid("A physical address carrier differs from its qualified native source character set.");
            }
        }
    }

    /// <summary>Checks an installed copied value domain against the already qualified Address carrier.</summary>
    internal static void ValidateCopiedField(
        IProperty origin,
        IProperty carrier,
        ITypeMappingSource? mappings
    )
    {
        if (origin.ClrType != carrier.ClrType
            || origin.IsNullable != carrier.IsNullable
            || carrier.GetColumnName() != carrier.Name)
        {
            throw Invalid("An installed observed field changed its copied source type, NULL contract or alias.");
        }

        var expected = AddressMapping(origin, mappings);
        var actual = AddressMapping(carrier, mappings);
        ValidateNativeMapping(carrier, expected, actual);

        // WHY: Native indexing may materialize an inferred facet on a stored field. Its
        // effective value domain must match; query-only carriers also preserve annotation absence.
        if ((carrier.GetMaxLength() ?? actual.Size) != (origin.GetMaxLength() ?? expected.Size)
            || (carrier.GetPrecision() ?? actual.Precision) != (origin.GetPrecision() ?? expected.Precision)
            || (carrier.GetScale() ?? actual.Scale) != (origin.GetScale() ?? expected.Scale)
            || (carrier.IsUnicode() ?? actual.IsUnicode) != (origin.IsUnicode() ?? expected.IsUnicode)
            || (carrier.IsFixedLength() ?? actual.IsFixedLength) != (origin.IsFixedLength() ?? expected.IsFixedLength))
        {
            throw Invalid("An installed observed field changed its effective copied source facets.");
        }

        if (carrier.DeclaringType.Model is not RuntimeModel)
        {
            var first = origin
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .Select(annotation => (annotation.Name, Value: annotation.Value as string))
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .ToArray();

            var second = carrier
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .Select(annotation => (annotation.Name, Value: annotation.Value as string))
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .ToArray();

            if (!StringComparer.OrdinalIgnoreCase.Equals(origin.GetCollation(), carrier.GetCollation())
                || !first.SequenceEqual(second))
            {
                throw Invalid("An installed observed field changed its copied native character domain.");
            }
        }
    }

    private static void ValidateCopiedMapping(
        IProperty origin,
        IProperty carrier,
        RelationalTypeMapping expected,
        RelationalTypeMapping actual
    )
    {
        ValidateNativeMapping(carrier, expected, actual);

        if (carrier.GetMaxLength() != origin.GetMaxLength()
            || carrier.GetPrecision() != origin.GetPrecision()
            || carrier.GetScale() != origin.GetScale()
            || carrier.IsUnicode() != origin.IsUnicode()
            || carrier.IsFixedLength() != origin.IsFixedLength())
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }
    }

    private static void ValidateNativeMapping(
        IProperty carrier,
        RelationalTypeMapping expected,
        RelationalTypeMapping actual
    )
    {
        if (actual.StoreType != expected.StoreType
            || (actual.Converter?.ProviderClrType ?? actual.ClrType)
            != (expected.Converter?.ProviderClrType ?? expected.ClrType)
            || actual.DbType != expected.DbType
            || actual.Size != expected.Size
            || actual.Precision != expected.Precision
            || actual.Scale != expected.Scale
            || actual.IsUnicode != expected.IsUnicode
            || actual.IsFixedLength != expected.IsFixedLength
            || !SameCodec(expected.Converter, actual.Converter)
            || (carrier.GetValueConverter() is { } configured && !SameCodec(expected.Converter, configured)))
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }
    }

    private static RelationalTypeMapping AddressMapping(
        IProperty property,
        ITypeMappingSource? mappings
    ) => (property.FindTypeMapping() ?? mappings?.FindMapping(property)) as RelationalTypeMapping
        ?? throw Invalid("A physical address carrier requires an actual qualified relational property mapping.");

    private static bool SameCodec(
        ValueConverter? expected,
        ValueConverter? actual
    ) => expected is null
        ? actual is null
        : actual is not null
        && expected.ModelClrType == actual.ModelClrType
        && expected.ProviderClrType == actual.ProviderClrType
        && GraphDeclarationMerge.Equivalent(
            expected.ConvertToProviderExpression,
            actual.ConvertToProviderExpression)
        && GraphDeclarationMerge.Equivalent(
            expected.ConvertFromProviderExpression,
            actual.ConvertFromProviderExpression);
}
