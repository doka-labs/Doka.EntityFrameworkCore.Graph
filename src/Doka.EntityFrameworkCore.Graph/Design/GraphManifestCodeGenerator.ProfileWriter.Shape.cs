namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
    private sealed partial class ProfileWriter
    {
        internal object?[] Shape()
        {
            _shape = true;
            var selected = StorageProperties(_descriptor)
                .ToHashSet();

            _shapeProperties = selected;
            var tables = StorageEntities(_descriptor);
            var observedEntities = _descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(_descriptor.Workset.InstalledResultEntities)
                .Select(entity => entity.Name)
                .ToHashSet(StringComparer.Ordinal);

            var checks = tables[0].Model is RuntimeModel
                ? _descriptor.StorageChecks
                : StorageChecks(_descriptor);

            object?[] result =
            [
                GraphManifest.StorageFormat,
                _descriptor.Identity, (int)_descriptor.Kind, _descriptor.IsMultigraph,
                _descriptor.AllowSelfEdges, Type(_descriptor.GraphKeyType), Type(_descriptor.NodeKeyType),
                Type(_descriptor.EdgeKeyType), _descriptor
                    .Sources
                    .Select(Source)
                    .ToArray(),
                Adjacency(_descriptor.Adjacency, false),
                _descriptor.FixedInstanceKey is { } fixedKey
                    ? Constant(new GraphConstantValue(_descriptor.GraphKeyType, fixedKey.UntypedValue))
                    : null,
                Expr(_descriptor.TimeConverter), _descriptor.HasOpaqueTimeConverter,
                tables
                    .Select(entity => ShapeTable(entity, selected, observedEntities, checks))
                    .ToArray(),
                ShapeNativeProperties(),
                ShapeNativeIndexes(),
                _descriptor.NativeFacts is { } native
                    ? new object?[]
                    {
                        native.ProviderName, (int)native.TimePrecision, native.RequiresAccessPathQualification,
                    }
                    : null,
            ];

            return result
                .Append(Coverage(false))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private object?[] ShapeTable(
            IEntityType entity,
            HashSet<IReadOnlyProperty> selected,
            HashSet<string> observedEntities,
            IReadOnlyList<GraphStorageCheckFacts> checks
        ) =>
        [
            entity.Name,
            entity.GetSchema(),
            entity.GetTableName(),
            entity
                .GetProperties()
                .Where(selected.Contains)
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .Select(property => ShapeColumn(entity, property, observedEntities))
                .ToArray(),
            ShapeKeys(entity, selected),
            ShapeForeignKeys(entity, selected),
            checks
                .Single(check => check.EntityName == entity.Name)
                .Sql
                .ToArray(),
            entity
                .GetDeclaredQueryFilters()
                .OrderBy(filter => filter.Key, StringComparer.Ordinal)
                .Select(filter => new object?[] { filter.Key, Expr(filter.Expression) })
                .ToArray(),
            ShapeIndexes(entity, selected),
        ];

        private object?[] ShapeColumn(
            IEntityType entity,
            IProperty property,
            HashSet<string> observedEntities
        )
        {
            var innerNative = _descriptor.NativeFacts?.Properties.FirstOrDefault(fact =>
                fact.EntityName == property.DeclaringType.Name
                && fact.PropertyName == property.Name
                && fact.TableName == entity.GetTableName()
                && fact.Schema == entity.GetSchema());

            // WHY: HasConversion<TProvider>() can select a codec before EF publishes it
            // on the property. Generated models then materialize that same selected codec.
            var converter = innerNative?.SelectedValueConverter
                ?? property.FindTypeMapping()
                    ?.Converter
                ?? property.GetValueConverter();

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            return new object?[]
                {
                    property.Name,
                    Type(property.ClrType),
                    property.GetColumnName(),
                    property.IsNullable,
                    (int)property.ValueGenerated,
                    innerNative?.ColumnType,
                    property.GetMaxLength(),
                    property.GetPrecision(),
                    property.GetScale(),

                    // WHY: Runtime collation metadata is removed; native facts retain the resolved
                    // column.
                    innerNative?.Collation,
                    property.IsUnicode(),
                    property.IsFixedLength(),
                    Expr(converter?.ConvertToProviderExpression),
                    Expr(converter?.ConvertFromProviderExpression),
                }
                .Concat(
                    new[]
                    {
                        observedEntities.Contains(entity.Name)
                            ? property.FindAnnotation(RelationalAnnotationNames.DefaultValue) is not
                                null
                            : null,
                        true switch
                        {
                            _ when observedEntities.Contains(entity.Name) => true switch
                            {
                                _ when entity.Model is RuntimeModel => innerNative
                                    ?.ExpectedStagingDefaultSql,
                                _ => property
                                    .FindAnnotation(RelationalAnnotationNames.DefaultValueSql)
                                    ?.Value,
                            },
                            _ => null,
                        },
                        observedEntities.Contains(entity.Name)
                            ? property.FindAnnotation(RelationalAnnotationNames.ComputedColumnSql)
                                    ?.Value
                                is not null
                            : null,
                    })
                .ToArray();
        }

        private static object?[][] ShapeKeys(
            IEntityType entity,
            HashSet<IReadOnlyProperty> selected
        ) => entity
            .GetKeys()
            .Where(key => key.Properties.Count > 0 && selected.Contains(key.Properties[0]))
            .OrderBy(
                key => string.Join("|", key.Properties.Select(property => property.Name)),
                StringComparer.Ordinal)
            .Select(key => new object?[]
            {
                key.IsPrimaryKey(),
                key
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
            })
            .ToArray();

        private static object?[][] ShapeForeignKeys(
            IEntityType entity,
            HashSet<IReadOnlyProperty> selected
        ) => entity
            .GetForeignKeys()
            .Where(key => key.Properties.Any(selected.Contains))
            .OrderBy(
                key => string.Join("|", key.Properties.Select(property => property.Name)),
                StringComparer.Ordinal)
            .Select(key => new object?[]
            {
                key
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
                key.PrincipalEntityType.Name,
                key
                    .PrincipalKey
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
                (int)key.DeleteBehavior,
            })
            .ToArray();

        private static object?[][] ShapeIndexes(
            IEntityType entity,
            HashSet<IReadOnlyProperty> selected
        ) => entity
            .GetIndexes()
            .Where(index => index.Properties.Count > 0 && selected.Contains(index.Properties[0]))
            .OrderBy(
                index => string.Join("|", index.Properties.Select(property => property.Name)),
                StringComparer.Ordinal)
            .Select(index => new object?[]
            {
                index
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
                index.IsUnique,
            })
            .ToArray();

        private object?[][]? ShapeNativeProperties() => _descriptor
            .NativeFacts
            ?.Properties
            .OrderBy(property => property.EntityName, StringComparer.Ordinal)
            .ThenBy(property => property.PropertyName, StringComparer.Ordinal)
            .ThenBy(property => property.Schema, StringComparer.Ordinal)
            .ThenBy(property => property.TableName, StringComparer.Ordinal)
            .Select(property => new object?[]
                {
                    property.EntityName,
                    property.PropertyName,
                    property.Schema,
                    property.TableName,
                    property.ColumnName,
                    property.ColumnType,
                    property.ProviderClrType is { } type
                        ? Type(type)
                        : null,
                    property.Collation,
                    CharacterSet(property.CharacterSet),
                    property.MaxLength,
                    property.Precision,
                    property.Scale,
                    property.Unicode,
                    property.IsNullable,
                }
                .Append(property.ExpectedStagingDefaultSql)
                .ToArray())
            .ToArray();

        private object?[][]? ShapeNativeIndexes() => _descriptor
            .NativeFacts
            ?.Indexes
            .OrderBy(index => index.EntityName, StringComparer.Ordinal)
            .ThenBy(index => string.Join("|", index.Properties), StringComparer.Ordinal)
            .ThenBy(index => index.IsPrincipalKey)
            .ThenBy(index => index.IsUnique)
            .Select(index => new object?[]
            {
                index.EntityName,
                index.Properties.ToArray(),
                index.IsPrincipalKey,
                index.IsUnique,
                index.Descending?.ToArray(),
                index.PrefixLengths?.ToArray(),
                index.Filter,
                index.FullText,
                index.Spatial,
                index.WithoutOverlaps,
                index.SupportsLeftPrefix,
                index.HasUnsupportedOptions,
            })
            .ToArray();
    }
}
