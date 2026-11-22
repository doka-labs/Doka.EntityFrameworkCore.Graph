namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    /// <summary>Names one query-only scalar carrier without introducing a Host or installed storage address.</summary>
    internal static string LiteralEntityName(
        string identity,
        string sourcePath,
        string slot
    ) => Name(identity) + ":Literal:" + Name(sourcePath + "\0" + slot);

    /// <summary>Shares native scalar qualification between carrier reuse and manifest anchor selection.</summary>
    internal static bool MatchesLiteral(
        IReadOnlyProperty property,
        Type type,
        GraphNativeValueFacts native,
        CoreTypeMapping? selectedMapping
    )
    {
        if (property.ClrType != type
            || selectedMapping is not RelationalTypeMapping mapping)
        {
            return false;
        }

        var converter = mapping.Converter;

        if ((converter?.ModelClrType ?? mapping.ClrType) != type
            || !SameCodec(native.Converter, converter)
            || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreType, native.ColumnType)
            || (converter?.ProviderClrType ?? mapping.ClrType) != native.ProviderClrType
            || (property.GetMaxLength() ?? mapping.Size) != native.MaxLength
            || (property.GetPrecision() ?? mapping.Precision) != native.Precision
            || (property.GetScale() ?? mapping.Scale) != native.Scale
            || (property.IsUnicode() ?? mapping.IsUnicode) != native.Unicode)
        {
            return false;
        }

        // WHY: Rich equality facets are checked before EF strips runtime annotations. Shape
        // verification then uses the retained native facts and the same live scalar mapping.
        if (property.DeclaringType.Model is RuntimeModel)
        {
            return true;
        }

        var characterSets = property
            .GetAnnotations()
            .Where(annotation =>
                annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            .ToArray();

        return StringComparer.OrdinalIgnoreCase.Equals(property.GetCollation(), native.Collation)
            && (native.CharacterSet is { } characterSet
                ? characterSets.Length == 1
                && characterSets[0].Name == characterSet.AnnotationName
                && characterSets[0].Value is string value
                && StringComparer.OrdinalIgnoreCase.Equals(value, characterSet.Value)
                : characterSets.Length == 0);
    }

    /// <summary>Shares exact bound key-slot origins with qualified carrier construction.</summary>
    internal static IEnumerable<(string Slot, GraphBoundKey Key)> KeySlots(
        GraphBoundSource source
    ) => KeySlots<GraphBoundKey, GraphBoundRole>(
        [source.GraphKey, source.Key, source.SourceKey, source.TargetKey],
        source.Roles,
        static role => role.KeyBinding);

    /// <summary>Shares the same key-slot origins with generated-model anchor publication.</summary>
    internal static IEnumerable<(string Slot, GraphKeyDescriptor Key)> KeySlots(
        GraphSourceDescriptor source
    ) => KeySlots<GraphKeyDescriptor, GraphRoleDescriptor>(
        [source.GraphKey, source.Key, source.SourceKey, source.TargetKey],
        source.Roles,
        static role => role.KeyBinding);

    private static IEnumerable<(string Slot, TKey Key)> KeySlots<TKey, TRole>(
        IReadOnlyList<TKey?> keys,
        IReadOnlyList<TRole> roles,
        Func<TRole, TKey?> select
    )
        where TKey : class
    {
        for (var index = 0; index < keys.Count; index++)
        {
            if (keys[index] is { } key)
            {
                yield return (index switch { 0 => "Graph", 1 => "Identity", 2 => "Source", _ => "Target" }, key);
            }
        }

        for (var index = 0; index < roles.Count; index++)
        {
            if (select(roles[index]) is { } role)
            {
                yield return ("Role" + index.ToString(CultureInfo.InvariantCulture), role);
            }
        }
    }

    /// <summary>Finds only the carrier belonging to this exact original key and literal component.</summary>
    internal static IProperty? LiteralAnchor(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key,
        GraphKeyComponentDescriptor component
    )
    {
        if (component.Literal is null
            || !key.Components.Any(candidate => ReferenceEquals(candidate, component)))
        {
            return null;
        }

        // WHY: Search the indexed source description for this exact key's original literal carrier.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];
            foreach (var candidate in KeySlots(source))
            {
                if (!ReferenceEquals(candidate.Key, key))
                {
                    continue;
                }

                var name = LiteralEntityName(definition.Identity, source.Path, candidate.Slot);
                var entity = source.Metadata.Model.FindEntityType(name);

                if (entity is null)
                {
                    return null;
                }

                var property = entity.FindProperty("V" + component.Index.ToString(CultureInfo.InvariantCulture));

                if (entity.FindAnnotation(AnnotationName)
                        ?.Value is not true
                    || entity.GetTableName() is not null
                    || entity.GetViewName() is not null
                    || entity.FindPrimaryKey() is not null)
                {
                    throw Invalid("A literal scalar carrier differs from its exact query-only key coordinate.");
                }

                if (property is not null
                    && (property.ClrType != component.ClrType || property.IsNullable))
                {
                    throw Invalid("A literal scalar carrier lost its required native component type.");
                }

                return property;
            }
        }

        return null;
    }
}
