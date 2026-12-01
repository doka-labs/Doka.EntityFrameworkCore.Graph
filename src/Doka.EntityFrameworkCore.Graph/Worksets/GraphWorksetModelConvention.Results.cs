namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphWorksetModelConvention
{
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
}
