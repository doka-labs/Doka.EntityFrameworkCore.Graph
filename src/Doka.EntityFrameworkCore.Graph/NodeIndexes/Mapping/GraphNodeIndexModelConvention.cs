namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares only configured database-index storage using existing typed EF metadata.</summary>
internal static class GraphNodeIndexModelConvention
{
    internal const string AnnotationName = "Doka:Graph:NodeIndex";
    private static readonly string[] s_slot = ["IndexSlot"];
    private static readonly string[] s_generation = ["Generation"];
    private static readonly string[] s_generationOrdinal = ["Generation", "Ordinal"];

    internal static void Apply(
        IConventionModel model,
        IReadOnlyList<GraphBoundDefinition> definitions,
        ITypeMappingSource mappings
    )
    {
        // WHY: Conventions mutate one model; preserve definition order and avoid concurrent metadata access.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            // WHY: Only explicitly declared database indexes own permanent tables.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var indexOrdinal = 0; indexOrdinal < definition.NodeIndexes.Count; indexOrdinal++)
            {
                var index = definition.NodeIndexes[indexOrdinal];

                if (index.Declaration.Storage is not GraphNodeIndexStorage.Database)
                {
                    if (index.Declaration.Visibility is GraphNodeIndexVisibility.Synchronous)
                    {
                        ApplyRevisionOwner(model, definition, index, mappings);
                    }

                    continue;
                }

                Apply(model, definition, index, mappings);
            }
        }
    }

    private static void Apply(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundNodeIndex index,
        ITypeMappingSource mappings
    )
    {
        var declaration = index.Declaration;
        var first = index.Sources[0];
        var graph = first.Source.GraphKey?.Components ?? [];
        var node = first.Source.Key?.Components
            ?? throw Invalid("A node index requires its source's complete canonical node key.");

        var sort = first.SortKey?.Components ?? [];
        var entityPrefix = "Doka:Graph:NodeIndex:" + definition.Identity + ":" + declaration.Name;
        var tablePrefix = declaration.TablePrefix
            ?? "DGIN_"
            + Convert
                .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entityPrefix)))[..20]
            + "_";

        var header = Row(model, entityPrefix + ":Header", tablePrefix + "Header", declaration.Schema);
        var generation = Row(model, entityPrefix + ":Generation", tablePrefix + "Generation", declaration.Schema);
        var rows = Row(model, entityPrefix + ":Node", tablePrefix + "Node", declaration.Schema);
        var graphColumns = Names("G", graph.Count);
        var keyColumns = Names("K", node.Count);
        var sortColumns = Names("O", sort.Count);

        Operational(header, "IndexSlot", typeof(int), mappings);
        Operational(header, "ActiveGeneration", typeof(Guid?), mappings);
        Copy(header, "G", graph, mappings);
        var headerKey = Properties(header, s_slot.Concat(graphColumns));
        var headerPrincipal = header.FindPrimaryKey()
            ?? header.SetPrimaryKey(headerKey)
            ?? throw Invalid("Another convention rejected node-index header ownership.");

        Operational(generation, "Generation", typeof(Guid), mappings);
        Operational(generation, "IndexSlot", typeof(int), mappings);
        Operational(generation, "Root", typeof(long?), mappings);
        Operational(generation, "Count", typeof(long), mappings);
        Copy(generation, "G", graph, mappings);
        var generationKey = Properties(generation, s_generation);
        var generationPrincipal = generation.FindPrimaryKey()
            ?? generation.SetPrimaryKey(generationKey)
            ?? throw Invalid("Another convention rejected node-index generation ownership.");

        ForeignKey(
            generation,
            Properties(generation, headerKey.Select(property => property.Name)),
            headerPrincipal,
            header);

        AddIndex(generation, headerKey.Select(property => property.Name));

        Operational(rows, "Generation", typeof(Guid), mappings);
        Operational(rows, "Ordinal", typeof(long), mappings);
        Operational(rows, "NodeRank", typeof(long), mappings);
        Operational(rows, "MinimumNodeRank", typeof(long), mappings);
        Operational(rows, "SourceOrdinal", typeof(int), mappings);
        Operational(rows, "Left", typeof(long?), mappings);
        Operational(rows, "Right", typeof(long?), mappings);
        Operational(rows, "SplitAxis", typeof(int), mappings);
        Operational(rows, "SplitValue", typeof(double), mappings);
        Copy(rows, "G", graph, mappings);
        Copy(rows, "K", node, mappings);
        Copy(rows, "O", sort, mappings);

        // WHY: Store coordinates as independently queryable numeric columns, not a serialized index blob.
        for (var axis = 0; axis < declaration.Coordinates.Count; axis++)
        {
            Operational(rows, "A" + axis.ToString(CultureInfo.InvariantCulture), typeof(double), mappings);
        }

        _ = rows.FindPrimaryKey()
            ?? rows.SetPrimaryKey(Properties(rows, s_generationOrdinal))
            ?? throw Invalid("Another convention rejected stable node-index node ordinals.");

        ForeignKey(rows, Properties(rows, s_generation), generationPrincipal, generation);
        AddIndex(rows, graphColumns.Concat(s_generationOrdinal));
        AddIndex(rows, s_generation.Append("NodeRank"));

        if (sortColumns.Length > 0)
        {
            // WHY: Duplicate sort keys remain legal; only the generation ordinal is independently unique.
            AddIndex(
                rows,
                s_generation
                    .Concat(sortColumns)
                    .Append("Ordinal"));
        }

        index.Tables = new GraphNodeIndexTables(
            header.Name,
            generation.Name,
            rows.Name,
            Array.AsReadOnly(graphColumns),
            Array.AsReadOnly(keyColumns),
            Array.AsReadOnly(sortColumns));
    }

    /// <summary>Stores only a transactional freshness owner for synchronous process indexes.</summary>
    private static void ApplyRevisionOwner(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundNodeIndex index,
        ITypeMappingSource mappings
    )
    {
        var graph = index.Sources[0].Source.GraphKey?.Components ?? [];
        var prefix = "Doka:Graph:NodeIndex:" + definition.Identity + ":" + index.Declaration.Name;
        var tablePrefix = "DGIN_"
            + Convert
                .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prefix)))[..20]
            + "_";

        var owner = Row(model, prefix + ":Header", tablePrefix + "Header", index.Declaration.Schema);
        var columns = Names("G", graph.Count);
        Operational(owner, "IndexSlot", typeof(int), mappings);
        Operational(owner, "Revision", typeof(Guid), mappings);
        Copy(owner, "G", graph, mappings);
        _ = owner.FindPrimaryKey()
            ?? owner.SetPrimaryKey(Properties(owner, s_slot.Concat(columns)))
            ?? throw Invalid("Another convention rejected the process index freshness owner.");

        index.RevisionOwner = new GraphNodeIndexRevisionOwnerDescriptor(owner.Name, Array.AsReadOnly(columns));
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IConventionEntityType Row(
        IConventionModel model,
        string entityName,
        string tableName,
        string? schema
    )
    {
        var row = model.FindEntityType(entityName);

        if (row is not null)
        {
            if (row.FindAnnotation(AnnotationName)
                    ?.Value is not true
                || row.ClrType != typeof(Dictionary<string, object>)
                || row.GetTableName() != tableName
                || row.GetSchema() != schema)
            {
                throw Invalid("Node-index storage metadata is already owned by an incompatible mapping.");
            }

            return row;
        }

        if (model
            .GetEntityTypes()
            .Any(entity => entity.GetTableName() == tableName && entity.GetSchema() == schema))
        {
            throw Invalid("A node-index table name is already used by another model entity.");
        }

        row = model.AddEntityType(entityName, typeof(Dictionary<string, object>))
            ?? throw Invalid("Another convention rejected node-index storage.");

        row.SetAnnotation(AnnotationName, true);
        row.SetAnnotation(GraphWorksetDescriptor.AnnotationName, true);
        row.SetTableName(tableName);
        row.SetSchema(schema);

        return row;
    }

    private static void Copy(
        IConventionEntityType row,
        string prefix,
        IReadOnlyList<GraphBoundKeyComponent> components,
        ITypeMappingSource mappings
    )
    {
        // WHY: The canonical component ordinal is shared by projection, storage, and native predicates.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < components.Count; index++)
        {
            var component = components[index];
            var name = prefix + index.ToString(CultureInfo.InvariantCulture);

            if (component.Property is not { } source)
            {
                Operational(row, name, component.ClrType, mappings);
                continue;
            }

            var property = Property(row, name, source.ClrType, source.IsNullable);
            var nativeMapping = source.FindTypeMapping()
                ?? mappings.FindMapping((IProperty)source)
                ?? throw Invalid("A copied index component has no qualified native mapping.");

            property.SetMaxLength(source.GetMaxLength());
            property.SetPrecision(source.GetPrecision());
            property.SetScale(source.GetScale());
            property.SetIsUnicode(source.IsUnicode());
            property.SetIsFixedLength(source.IsFixedLength());
            property.SetCollation(source.GetCollation());
            property.SetColumnType((nativeMapping as RelationalTypeMapping)?.StoreType);
            var mutable = (IMutableProperty)property;
            mutable.SetValueConverter((Type?)null);
            mutable.SetValueConverter(nativeMapping.Converter);
            mutable.SetProviderClrType(
                nativeMapping.Converter is null
                    ? nativeMapping.ClrType
                    : null);

            mutable.SetTypeMapping(nativeMapping);

            foreach (var annotation in source.GetAnnotations())
            {
                if (annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                {
                    property.SetAnnotation(annotation.Name, annotation.Value);
                }
            }
        }
    }

    private static void Operational(
        IConventionEntityType row,
        string name,
        Type type,
        ITypeMappingSource mappings
    )
    {
        var property = Property(row, name, type, Nullable.GetUnderlyingType(type) is not null);
        var mutable = (IMutableProperty)property;

        // WHY: Private ownership fields are protocol values, not host-wide domain-converter inputs.
        mutable.SetValueConverter((Type?)null);
        mutable.SetValueConverter((ValueConverter?)null);
        mutable.SetProviderClrType(type);
        mutable.SetValueComparer((Type?)null);
        mutable.SetValueComparer((ValueComparer?)null);
        mutable.SetColumnType(null);
        mutable.SetCollation(null);
        mutable.SetMaxLength(null);
        mutable.SetPrecision(null);
        mutable.SetScale(null);
        mutable.SetIsUnicode(null);
        mutable.SetIsFixedLength(null);

        foreach (var annotation in property
            .GetAnnotations()
            .ToArray())
        {
            if (annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            {
                mutable.RemoveAnnotation(annotation.Name);
            }
        }

        mutable.SetTypeMapping(
            mappings.FindMapping((IProperty)property)
            ?? throw Invalid("A private node-index field has no qualified native mapping."));
    }

    private static IConventionProperty Property(
        IConventionEntityType row,
        string name,
        Type type,
        bool nullable
    )
    {
        var property = row.FindProperty(name)
            ?? row.AddIndexerProperty(name, type)
            ?? throw Invalid("Another convention rejected a node-index field.");

        if (property.ClrType != type)
        {
            throw Invalid("A node-index field changed its qualified CLR type.");
        }

        property.SetIsNullable(nullable);
        property.SetValueGenerated(ValueGenerated.Never);

        return property;
    }

    private static IConventionProperty[] Properties(
        IConventionEntityType row,
        IEnumerable<string> names
    ) => names
        .Select(name => row.FindProperty(name)
            ?? throw Invalid("A node-index ownership component is missing."))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] Names(
        string prefix,
        int count
    ) => Enumerable
        .Range(0, count)
        .Select(index => prefix + index.ToString(CultureInfo.InvariantCulture))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void ForeignKey(
        IConventionEntityType dependent,
        IReadOnlyList<IConventionProperty> properties,
        IConventionKey key,
        IConventionEntityType principal
    )
    {
        var foreignKey = dependent.FindForeignKey(properties, key, principal)
            ?? dependent.AddForeignKey(properties, key, principal, setComponentConfigurationSource: true)
            ?? throw Invalid("Another convention rejected node-index generation ownership.");

        foreignKey.SetIsRequired(true);
        foreignKey.SetDeleteBehavior(DeleteBehavior.Cascade);
    }

    private static void AddIndex(
        IConventionEntityType row,
        IEnumerable<string> names
    )
    {
        var properties = Properties(row, names);
        var index = row.FindIndex(properties)
            ?? row.AddIndex(properties)
            ?? throw Invalid("Another convention rejected a node-index access path.");

        index.SetIsUnique(false);
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(message);
}
