namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares query metadata and explicit installed schema before native index budgeting.</summary>
internal static partial class GraphWorksetModelConvention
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

            ApplyInstalledRows(model, prefix, installed, graph, key);
            ApplyInstalledResults(model, definition, installed);
            ApplyObserved(model, definition, installed, typeMappingSource);
        }
    }

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);
}
