namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares query metadata and explicit installed schema before native index budgeting.</summary>
internal static class GraphWorksetModelConvention
{
    /// <summary>Adds only missing native scalar carriers after the provider has qualified every literal.</summary>
    internal static void ApplyLiteralCarriers(
        IConventionModel model,
        GraphBoundDefinition definition,
        ITypeMappingSource typeMappingSource
    )
    {
        ApplyResult(model, definition, typeMappingSource);
        var prefix = GraphWorksetDescriptor.Name(definition.Identity);
        var existing = model
            .GetEntityTypes()
            .Where(entity =>
                (entity.Name.StartsWith(prefix + ":", StringComparison.Ordinal)
                    && !entity.Name.StartsWith(prefix + ":Literal:", StringComparison.Ordinal))
                || definition.Adjacency?.Tables.ContainsValue(entity) is true)
            .SelectMany(entity => entity.GetProperties())
            .ToArray();

        // WHY: Process the indexed source description while declaring each key's literal carriers.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];
            foreach (var (slot, key) in GraphWorksetDescriptor.KeySlots(source))
            {
                // WHY: Inspect indexed key components before declaring each eligible literal carrier.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < key.Components.Count; index++)
                {
                    var component = key.Components[index];

                    if (component.Literal is null)
                    {
                        continue;
                    }

                    var native = component.NativeValue
                        ?? throw Conflict("A literal scalar carrier requires actual qualified native mapping facts.");

                    var anchor = existing
                        .Where(property => property.ClrType == component.ClrType)
                        .Select(property => (Property: property, Mapping: property.FindTypeMapping()
                            ?? typeMappingSource.FindMapping((IProperty)property)))
                        .FirstOrDefault(candidate => GraphWorksetDescriptor.MatchesLiteral(
                            candidate.Property,
                            component.ClrType,
                            native,
                            candidate.Mapping));

                    if (anchor is { Property: { } matchedProperty, Mapping: { } matchedMapping })
                    {
                        // WHY: Capture serializes this same qualified anchor before EF publishes
                        // mapping caches for convention-added workset properties.
                        ((IMutableProperty)matchedProperty).SetTypeMapping(matchedMapping);
                        continue;
                    }

                    var row = Row(
                        model,
                        GraphWorksetDescriptor.LiteralEntityName(definition.Identity, source.Path, slot));

                    var property = Operational(
                        row,
                        "V" + component.Index.ToString(CultureInfo.InvariantCulture),
                        component.ClrType);

                    // WHY: The provider's captured scalar mapping is authoritative, including a
                    // legitimate enum codec. Domain-wide Host conventions must not replace it.
                    property.SetValueConverter(native.Converter);
                    property.SetProviderClrType(native.ProviderClrType);
                    property.SetColumnType(native.ColumnType);
                    property.SetMaxLength(native.MaxLength);
                    property.SetPrecision(native.Precision);
                    property.SetScale(native.Scale);
                    property.SetIsUnicode(native.Unicode);
                    property.SetCollation(native.Collation);

                    if (native.CharacterSet is { } characterSet)
                    {
                        property.SetAnnotation(characterSet.AnnotationName, characterSet.Value);
                    }

                    QueryOnly(row);
                }
            }
        }
    }

    internal static void Apply(
        IConventionModel model,
        IReadOnlyList<GraphBoundDefinition> definitions,
        ITypeMappingSource typeMappingSource
    )
    {
        // WHY: Declare metadata sequentially from the indexed graph definitions.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];
            var prefix = GraphWorksetDescriptor.Name(definition.Identity);
            var header = Row(model, prefix + ":Header");
            Operational(header, "GraphExists", typeof(bool));
            Operational(header, "SourceExists", typeof(bool));
            Operational(header, "TargetExists", typeof(bool));
            Operational(header, "Reachable", typeof(bool));
            Operational(header, "EndpointIntegrityValid", typeof(bool));
            QueryOnly(header);
            ApplyAddresses(model, definition, typeMappingSource);

            var node = definition.Sources.FirstOrDefault(source =>
                source.Declaration.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

            if (node?.Key is not { } key)
            {
                continue;
            }

            var graph = definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
                ?.GraphKey;

            var query = Row(model, prefix + ":Node");
            Components(query, graph, key);
            QueryOnly(query);
            ApplyResult(model, definition, typeMappingSource);

            if (definition.Declaration.Workset is not { } installed)
            {
                continue;
            }

            var scope = graph
                    ?.Components
                    .Select((_, index) => "G" + index.ToString(CultureInfo.InvariantCulture))
                    .ToArray()
                ?? [];

            var ownerKey = scope
                .Prepend("OperationId")
                .ToArray();

            var owner = Row(model, prefix + ":Owner");
            Operational(owner, "OperationId", typeof(Guid));
            CopyComponents(owner, "G", graph?.Components ?? []);
            owner.SetTableName(installed.TablePrefix + "Owner");
            owner.SetSchema(installed.Schema);
            var ownerProperties = Properties(owner, ownerKey);
            var principal = owner.FindPrimaryKey()
                ?? owner.SetPrimaryKey(ownerProperties)
                ?? throw Conflict("Another convention rejected the installed workset owner key.");

            var identity = ownerKey
                .Concat(
                    key.Components.Select((_, index) =>
                        "K" + index.ToString(CultureInfo.InvariantCulture)))
                .ToArray();

            foreach (var role in new[] { "Visited", "Current", "Next" })
            {
                var row = Row(model, prefix + ":" + role);
                Components(row, graph, key);
                row.SetTableName(installed.TablePrefix + role);
                row.SetSchema(installed.Schema);
                var identityProperties = Properties(row, identity);
                _ = row.FindPrimaryKey()
                    ?? row.SetPrimaryKey(identityProperties)
                    ?? throw Conflict("Another convention rejected a complete installed workset identity.");

                var sequence = Properties(
                    row,
                    ownerKey
                        .Append("Sequence")
                        .ToArray());

                var index = row.FindIndex(sequence)
                    ?? row.AddIndex(sequence)
                    ?? throw Conflict("Another convention rejected stable installed frontier continuation.");

                index.SetIsUnique(true);
                var dependent = Properties(row, ownerKey);
                var relationship = row.FindForeignKey(dependent, principal, owner)
                    ?? row.AddForeignKey(dependent, principal, owner, setComponentConfigurationSource: true)
                    ?? throw Conflict("Another convention rejected installed operation ownership.");

                relationship.SetDeleteBehavior(DeleteBehavior.Cascade);
                relationship.SetIsRequired(true);
            }

            ApplyInstalledResults(model, definition, installed);
            ApplyObserved(model, definition, installed, typeMappingSource);
        }
    }

    /// <summary>Declares a genuine operation-result tuple independently of source-provenance layouts.</summary>
    private static void ApplyResult(
        IConventionModel model,
        GraphBoundDefinition definition,
        ITypeMappingSource mappings
    )
    {
        var node = definition.Sources.FirstOrDefault(source =>
                source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            ?.Key;

        if (node is null)
        {
            return;
        }

        var row = Row(model, GraphWorksetDescriptor.Name(definition.Identity) + ":Result");
        ResultOperational(row, "Sequence", typeof(long));

        // WHY: A numeric first-step flag supports native MAX on providers that cannot aggregate booleans.
        ResultOperational(row, "Direct", typeof(int));
        ResultOperational(row, "Kind", typeof(EdgeKind));
        ResultOperational(row, "EffectOperation", typeof(long));
        ResultOperational(row, "EffectKind", typeof(GraphDirectEdgeChangeKind));

        if (definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
                ?.GraphKey is { } graph)
        {
            ResultComponents(row, "G", graph.Components, mappings);
        }

        foreach (var prefix in new[] { "O", "K", "S", "T" })
        {
            ResultComponents(row, prefix, node.Components, mappings);
        }

        if (definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                ?.Key is { } edge)
        {
            ResultComponents(row, "E", edge.Components, mappings);
        }

        QueryOnly(row);

        if (definition.Declaration.Workset is { } installed)
        {
            ApplyInstalledResults(model, definition, installed);
        }
    }

    private static void ApplyInstalledResults(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphWorksetDeclaration installed
    )
    {
        var prefix = GraphWorksetDescriptor.Name(definition.Identity);

        if (model.FindEntityType(prefix + ":Owner") is not { } owner
            || model.FindEntityType(prefix + ":Result") is not { } query)
        {
            return;
        }

        var scope = owner.FindPrimaryKey()!.Properties;

        // WHY: Declare each indexed result role before copying its operational and scalar query fields.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < GraphWorksetDescriptor.ResultRoles.Count; roleIndex++)
        {
            var role = GraphWorksetDescriptor.ResultRoles[roleIndex];
            var row = Row(model, prefix + ":Result" + role);
            Operational(row, "OperationId", typeof(Guid));

            foreach (var original in query.GetProperties())
            {
                if (original.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true)
                {
                    ResultOperational(row, original.Name, original.ClrType);
                }
                else
                {
                    Copy(row, original.Name, original);
                    var copied = row.FindProperty(original.Name)!;
                    copied.SetIsNullable(!original.Name.StartsWith('G'));

                    if (original.FindTypeMapping() is { } mapping)
                    {
                        ((IMutableProperty)copied).SetTypeMapping(mapping);
                    }
                }
            }

            row.SetIsKeyless(false);
            row.SetTableName(installed.TablePrefix + "Result" + role);
            row.SetSchema(installed.Schema);
            var owned = scope
                .Select(property => row.FindProperty(property.Name)!)
                .ToArray();

            var identity = owned
                .Append(row.FindProperty("Sequence")!)
                .ToArray();

            _ = row.FindPrimaryKey()
                ?? row.SetPrimaryKey(identity)
                ?? throw Conflict("Another convention rejected installed operation-result identity.");

            var principal = owner.FindPrimaryKey()!;
            var foreign = row.FindForeignKey(owned, principal, owner)
                ?? row.AddForeignKey(owned, principal, owner, setComponentConfigurationSource: true)
                ?? throw Conflict("Another convention rejected installed operation-result ownership.");

            foreign.SetIsRequired(true);
            foreign.SetDeleteBehavior(DeleteBehavior.Cascade);
        }
    }

    private static void ResultComponents(
        IConventionEntityType row,
        string prefix,
        IReadOnlyList<GraphBoundKeyComponent> components,
        ITypeMappingSource mappings
    )
    {
        for (var index = 0; index < components.Count; index++)
        {
            var component = components[index];
            var type = component.ClrType.IsValueType && Nullable.GetUnderlyingType(component.ClrType) is null
                ? typeof(Nullable<>).MakeGenericType(component.ClrType)
                : component.ClrType;

            var property = Property(row, prefix + index.ToString(CultureInfo.InvariantCulture), type);
            property.SetIsNullable(true);
            var mutable = (IMutableProperty)property;

            if (component.Property is { } origin)
            {
                var mapping = (origin.FindTypeMapping() ?? mappings.FindMapping((IProperty)origin))
                    as RelationalTypeMapping
                    ?? throw Conflict("An operation-result coordinate lost its actual native source mapping.");

                property.SetMaxLength(origin.GetMaxLength());
                property.SetPrecision(origin.GetPrecision());
                property.SetScale(origin.GetScale());
                property.SetIsUnicode(origin.IsUnicode());
                property.SetIsFixedLength(origin.IsFixedLength());
                property.SetCollation(origin.GetCollation() ?? property.GetCollation());
                property.SetColumnType(origin.GetColumnType() ?? mapping.StoreType);
                mutable.SetValueConverter((Type?)null);
                mutable.SetValueConverter(mapping.Converter);
                mutable.SetProviderClrType(
                    mapping.Converter is null
                        ? mapping.ClrType
                        : null);

                // WHY: Rediscovery can select a different native Guid codec profile for a nullable copied slot.
                mutable.SetTypeMapping(mapping);

                foreach (var annotation in origin
                    .GetAnnotations()
                    .Where(annotation =>
                        annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                        || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal)))
                {
                    property.SetAnnotation(annotation.Name, annotation.Value);
                }
            }
            else if (component.NativeValue is { } native)
            {
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                mutable.SetValueConverter((Type?)null);
                mutable.SetValueConverter(native.Converter);
                mutable.SetProviderClrType(
                    native.Converter is null
                        ? native.ProviderClrType
                        : null);

                if (native.Mapping is { } mapping)
                {
                    mutable.SetTypeMapping(mapping);
                }

                if (native.CharacterSet is { } charset)
                {
                    property.SetAnnotation(charset.AnnotationName, charset.Value);
                }
            }
        }
    }

    private static void ResultOperational(
        IConventionEntityType row,
        string name,
        Type type
    )
    {
        var property = Operational(row, name, type);

        if (type.IsEnum)
        {
            // WHY: Native protocol enums use their declared numeric domain, independent of Host codecs.
            property.SetProviderClrType(Enum.GetUnderlyingType(type));
        }
    }

    private static void ApplyObserved(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphWorksetDeclaration installed,
        ITypeMappingSource mappings
    )
    {
        var sources = GraphInstalledObservedLayout.Sources(definition);

        if (sources.Count == 0)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);
        var owner = Row(model, GraphWorksetDescriptor.ObservedOwnerName(prefix));
        Operational(owner, "OperationId", typeof(Guid));
        owner.SetIsKeyless(false);
        owner.SetTableName(installed.TablePrefix + "ObservedOwner");
        owner.SetSchema(installed.Schema);
        var principal = owner.FindPrimaryKey()
            ?? owner.SetPrimaryKey(Properties(owner, ["OperationId"]))
            ?? throw Conflict("Another convention rejected the installed observed owner identity.");

        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];
            var table = StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table)
                ?? throw Conflict("An installed observed source requires its actual physical table.");

            var row = Row(model, GraphWorksetDescriptor.ObservedRowName(prefix, source.Path));
            Operational(row, "OperationId", typeof(Guid));
            Operational(row, "Sequence", typeof(long));
            row.SetIsKeyless(false);
            row.SetTableName(installed.TablePrefix + "Observed" + sourceIndex.ToString(CultureInfo.InvariantCulture));
            row.SetSchema(installed.Schema);
            var fields = GraphWorksetDescriptor.AddressLayout(definition, source);

            // WHY: Copy the captured indexed address layout in its established field order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < fields.Count; fieldIndex++)
            {
                var field = fields[fieldIndex];
                CopyAddressField(row, field.Alias, field.Origin, table, mappings);
            }

            _ = row.FindPrimaryKey()
                ?? row.SetPrimaryKey(Properties(row, ["OperationId", "Sequence"]))
                ?? throw Conflict("Another convention rejected the installed observed sequence identity.");

            var operation = Properties(row, ["OperationId"]);
            var foreign = row.FindForeignKey(operation, principal, owner)
                ?? row.AddForeignKey(operation, principal, owner, setComponentConfigurationSource: true)
                ?? throw Conflict("Another convention rejected installed observed ownership.");

            foreign.SetIsRequired(true);
            foreign.SetDeleteBehavior(DeleteBehavior.Cascade);

            // WHY: Operation-scoped uniqueness comes from genuine pages, copies and EOF. Full
            // nonunique lookup tuples preserve aliases and fit without an invented Op-prefix budget.
            var tuples = GraphInstalledObservedLayout.Tuples(definition, source, fields);

            // WHY: Declare the captured indexed lookup tuples in their stable purpose order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var tupleIndex = 0; tupleIndex < tuples.Count; tupleIndex++)
            {
                var properties = Properties(row, tuples[tupleIndex]);
                var index = row.FindIndex(properties)
                    ?? row.AddIndex(properties)
                    ?? throw Conflict("Another convention rejected a full installed observed lookup.");

                index.SetIsUnique(false);
            }
        }
    }

    /// <summary>Checks final copied domains without resizing indexed storage after native budgeting.</summary>
    internal static void SealInstalledObserved(
        IConventionModel model,
        GraphBoundDefinition definition,
        ITypeMappingSource mappings
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);

        var sources = GraphInstalledObservedLayout.Sources(definition);

        // WHY: Seal the captured indexed source inventory after native budgeting has finished.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];
            var row = model.FindEntityType(GraphWorksetDescriptor.ObservedRowName(prefix, source.Path))
                ?? throw Conflict("An indexed installed observed source row disappeared after native budgeting.");

            var addressName = prefix + ":Address:" + GraphWorksetDescriptor.Name(source.EntityType.Name);
            var address = model.FindEntityType(addressName)
                ?? throw Conflict("An installed observed source lost its qualified query carrier.");

            var fields = GraphWorksetDescriptor.AddressLayout(definition, source);

            // WHY: Check each indexed address field against its matching stored and query aliases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < fields.Count; fieldIndex++)
            {
                var field = fields[fieldIndex];
                var expected = (IProperty)(address.FindProperty(field.Alias)
                    ?? throw Conflict("An installed observed source lost its exact Address alias."));

                var actual = (IProperty)(row.FindProperty(field.Alias)
                    ?? throw Conflict("An installed observed source lost its exact stored alias."));

                try
                {
                    GraphWorksetDescriptor.ValidateCopiedField(expected, actual, mappings);
                }
                catch (GraphMappingException)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        "Installed observed source '"
                        + source.Path
                        + "', field '"
                        + field.Origin.Name
                        + "' changed its copied domain during native index budgeting; a complete lossless lookup "
                        + "layout or an explicitly qualified alternative access algorithm is required.");
                }
            }
        }
    }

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

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);
}
