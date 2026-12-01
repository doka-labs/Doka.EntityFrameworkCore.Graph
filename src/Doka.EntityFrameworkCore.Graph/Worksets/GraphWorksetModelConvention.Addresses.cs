namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphWorksetModelConvention
{
    /// <summary>Copies exact source facets both before budgeting and after native inference has completed.</summary>
    internal static void ApplyAddresses(
        IConventionModel model,
        GraphBoundDefinition definition,
        ITypeMappingSource typeMappingSource
    )
    {
        ApplyResult(model, definition, typeMappingSource);

        foreach (var source in definition.Sources.DistinctBy(source => source.EntityType))
        {
            if (source.EntityType.FindPrimaryKey() is not { } primary)
            {
                continue;
            }

            var table = StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table);

            if (table is null
                && source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            var row = Row(
                model,
                GraphWorksetDescriptor.Name(definition.Identity)
                + ":Address:"
                + GraphWorksetDescriptor.Name(source.EntityType.Name));

            Operational(row, "Sequence", typeof(long));
            Operational(row, "ObservedInputMatch0", typeof(bool));
            Operational(row, "ObservedInputMatch1", typeof(bool));

            if (table is null)
            {
                // WHY: Existing view-backed Edge metadata remains a model query shape;
                // it does not acquire physical raw permission through a synthetic table.
                for (var index = 0; index < primary.Properties.Count; index++)
                {
                    Copy(row, "L" + index.ToString(CultureInfo.InvariantCulture), primary.Properties[index]);
                }

                QueryOnly(row);
                continue;
            }

            var fields = GraphWorksetDescriptor.NativeReadLayout(definition, source);

            // WHY: Copy the captured indexed native read layout without recomputing its metadata selection.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < fields.Count; fieldIndex++)
            {
                var field = fields[fieldIndex];
                CopyAddressField(row, field.Alias, field.Origin, table.Value, typeMappingSource);
            }

            QueryOnly(row);
        }
    }

    /// <summary>Shares one exact value-domain copy; source generation/default policies are never copied.</summary>
    private static void CopyAddressField(
        IConventionEntityType row,
        string alias,
        IConventionProperty origin,
        StoreObjectIdentifier table,
        ITypeMappingSource mappings
    )
    {
        var mapping = (origin.FindTypeMapping() ?? mappings.FindMapping((IProperty)origin))
            as RelationalTypeMapping
            ?? throw Conflict("A physical address origin has no actual relational property mapping.");

        var nullable = origin.IsColumnNullable(table);
        var property = Property(row, alias, GraphWorksetDescriptor.AddressCarrierType(origin, nullable));
        property.SetIsNullable(nullable);
        property.SetMaxLength(origin.GetMaxLength());
        property.SetPrecision(origin.GetPrecision());
        property.SetScale(origin.GetScale());
        property.SetIsUnicode(origin.IsUnicode());
        property.SetIsFixedLength(origin.IsFixedLength());
        property.SetColumnType(mapping.StoreType);
        var mutable = (IMutableProperty)property;
        mutable.SetValueConverter((Type?)null);
        mutable.SetValueConverter(mapping.Converter);

        // WHY: The compiled-model generator omits an instance codec when provider CLR type is explicit.
        mutable.SetProviderClrType(
            mapping.Converter is null
                ? mapping.ClrType
                : null);

        // WHY: EF owns physical NULL propagation for the unchanged nonnull source codec.
        mutable.SetTypeMapping(mapping);
        mutable.Sentinel = origin.Sentinel is { } sentinel
            ? mapping.Comparer.Snapshot(sentinel)
            : null;
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IConventionEntityType Row(
        IConventionModel model,
        string name
    )
    {
        var existing = model.FindEntityType(name);

        if (existing is not null)
        {
            if (existing.ClrType != typeof(Dictionary<string, object>)
                || existing.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                    ?.Value is not true)
            {
                throw Conflict("A workset metadata name is already owned by another model object.");
            }

            return existing;
        }

        var row = model.AddEntityType(name, typeof(Dictionary<string, object>))
            ?? throw Conflict("Another convention rejected a graph workset row.");

        row.SetAnnotation(GraphWorksetDescriptor.AnnotationName, true);

        return row;
    }

    private static void QueryOnly(
        IConventionEntityType row
    )
    {
        row.SetIsKeyless(true);

        // WHY: A null view marks an SQL-only root without inventing a permanent table or view for migrations.
        row.SetViewName(null);
        row.SetTableName(null);
    }

    private static void Components(
        IConventionEntityType row,
        GraphBoundKey? graph,
        GraphBoundKey key
    )
    {
        Operational(row, "OperationId", typeof(Guid));
        Operational(row, "Sequence", typeof(long));
        CopyComponents(row, "G", graph?.Components ?? []);
        CopyComponents(row, "K", key.Components);
    }

    private static void CopyComponents(
        IConventionEntityType row,
        string prefix,
        IReadOnlyList<GraphBoundKeyComponent> properties
    )
    {
        for (var index = 0; index < properties.Count; index++)
        {
            var name = prefix + index.ToString(CultureInfo.InvariantCulture);

            if (properties[index].Property is { } property)
            {
                Copy(row, name, property);
            }
            else
            {
                // WHY: A literal is a real frontier coordinate, with its own scalar representation,
                // but is never materialized as a new column on the source host entity.
                Operational(row, name, properties[index].ClrType);
            }
        }
    }

    private static void Copy(
        IConventionEntityType row,
        string name,
        IReadOnlyProperty source
    )
    {
        var property = Property(row, name, source.ClrType);
        property.SetMaxLength(source.GetMaxLength());
        property.SetPrecision(source.GetPrecision());
        property.SetScale(source.GetScale());
        property.SetIsUnicode(source.IsUnicode());
        property.SetIsFixedLength(source.IsFixedLength());

        if (source.FindAnnotation("Relational:ColumnType")
                ?.Value is string columnType)
        {
            property.SetColumnType(columnType);
        }

        if (source.GetCollation() is { } collation)
        {
            property.SetCollation(collation);
        }

        if (source.GetValueConverter() is { } converter)
        {
            property.SetValueConverter(converter);
        }

        if (source.GetProviderClrType() is { } providerType)
        {
            property.SetProviderClrType(providerType);
        }

        foreach (var annotation in source.GetAnnotations())
        {
            if (annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            {
                property.SetAnnotation(annotation.Name, annotation.Value);
            }
        }
    }

    private static IConventionProperty Property(
        IConventionEntityType row,
        string name,
        Type type
    )
    {
        var property = row.FindProperty(name)
            ?? row.AddIndexerProperty(name, type)
            ?? throw Conflict("Another convention rejected a typed graph workset property.");

        if (property.ClrType != type)
        {
            throw Conflict("A graph workset component changed its declared CLR type.");
        }

        property.SetIsNullable(false);
        property.SetValueGenerated(ValueGenerated.Never);

        return property;
    }

    private static IConventionProperty Operational(
        IConventionEntityType row,
        string name,
        Type type
    )
    {
        var property = Property(row, name, type);

        if (property.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
            ?.Value is true)
        {
            return property;
        }

        // WHY: Host-wide codecs describe domain fields, not the private allocator, owner or status protocol.
        var mutable = (IMutableProperty)property;
        mutable.SetValueConverter((ValueConverter?)null);
        mutable.SetValueConverter((Type?)null);
        mutable.SetProviderClrType(type);
        mutable.SetValueComparer((ValueComparer?)null);
        mutable.SetValueComparer((Type?)null);
        mutable.SetColumnType(null);
        mutable.SetCollation(null);
        mutable.SetIsFixedLength(null);
        mutable.SetMaxLength(null);
        mutable.SetPrecision(null);
        mutable.SetScale(null);
        mutable.SetIsUnicode(null);

        foreach (var annotation in property
            .GetAnnotations()
            .ToArray())
        {
            if (annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            {
                property.RemoveAnnotation(annotation.Name);
            }
        }

        property.SetAnnotation(GraphWorksetDescriptor.OperationalAnnotationName, true);

        return property;
    }

    private static IConventionProperty[] Properties(
        IConventionEntityType row,
        IReadOnlyList<string> names
    ) => names
        .Select(name => row.FindProperty(name)
            ?? throw Conflict("A graph workset key component is missing."))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
