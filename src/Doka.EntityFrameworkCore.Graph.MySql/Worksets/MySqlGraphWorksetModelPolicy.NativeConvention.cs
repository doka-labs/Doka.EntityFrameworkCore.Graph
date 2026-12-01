namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWorksetModelPolicy
{
    /// <summary>Refreshes only query Address fields from the actual post-budget source mapping.</summary>
    private sealed class FinalAddressConvention : IModelFinalizingConvention
    {
        private readonly IRelationalTypeMappingSource _mappings;

        public FinalAddressConvention(
            IRelationalTypeMappingSource mappings
        )
        {
            _mappings = mappings;
        }

        /// <inheritdoc />
        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<
                IConventionModelBuilder> context
        )
        {
            var model = modelBuilder.Metadata;
            var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

            // WHY: Apply and seal each definition's copied address and observed-result metadata in definition order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definitions.Count; index++)
            {
                GraphWorksetModelConvention.ApplyAddresses(model, definitions[index], _mappings);
                GraphWorksetModelConvention.SealInstalledObserved(model, definitions[index], _mappings);
                MySqlGraphResultLookupLayout.Seal(model, definitions[index], _mappings);
            }
        }
    }

    /// <summary>Copies configured native facets without forcing type mapping on a mutable EF model.</summary>
    private sealed class NativeConvention : IModelFinalizingConvention
    {
        private readonly IRelationalTypeMappingSource _mappings;
        private readonly MySqlGraphModelPolicy _native;

        internal NativeConvention(
            IRelationalTypeMappingSource mappings,
            MySqlGraphModelPolicy native
        )
        {
            _mappings = mappings;
            _native = native;
        }

        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<
                IConventionModelBuilder> context
        )
        {
            var model = modelBuilder.Metadata;
            var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

            // WHY: Plugin enumeration order must not place native facet capture before the helper rows exist.
            GraphWorksetModelConvention.Apply(model, definitions, _mappings);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
            {
                ApplyDefinition(model, definitions[definitionIndex]);
            }
        }

        private void ApplyDefinition(
            IConventionModel model,
            GraphBoundDefinition definition
        )
        {
            var prefix = GraphWorksetDescriptor.Name(definition.Identity);
            var observedEntities = GraphWorksetDescriptor
                .InstalledObservedEntitiesFor(definition)
                .Concat(GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))
                .ToHashSet(ReferenceEqualityComparer.Instance);

            foreach (var entity in model
                .GetEntityTypes()
                .Where(entity =>
                    entity.Name.StartsWith(prefix + ":", StringComparison.Ordinal)))
            {
                ApplyWorksetEntity(entity, definition, prefix, observedEntities.Contains(entity));
            }

            GraphWorksetModelLayout.Apply(
                model,
                definition,
                properties => _native.CanCreateOptionalIndex(
                    properties
                        .Cast<IConventionProperty>()
                        .ToArray()),
                Unsupported);

            MySqlGraphResultLookupLayout.Apply(model, definition, _mappings);
            ApplyAddressFacets(model, definition, prefix);
        }

        private void ApplyWorksetEntity(
            IConventionEntityType entity,
            GraphBoundDefinition definition,
            string prefix,
            bool observed
        )
        {
            var node = definition.Sources.FirstOrDefault(source =>
                source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

            var graph = definition.Sources.FirstOrDefault(source => source.GraphKey is not null);
            var resultRole = entity.Name == prefix + ":Result"
                || GraphWorksetDescriptor.ResultRoles.Any(role =>
                    entity.Name == prefix + ":Result" + role);

            foreach (var property in entity
                .GetProperties()
                .Where(property => property
                    .FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true))
            {
                ApplyOperationalProperty(property, resultRole, observed);
            }

            if (entity.GetTableName() is { } tableName)
            {
                if (tableName.Length > 64)
                {
                    throw Unsupported("A physical workset table name exceeds the native identifier limit.");
                }

                entity.SetAnnotation("Doka:MySql:StorageEngine", "InnoDB");
            }

            Copy(entity, "G", graph, graph?.GraphKey);
            Copy(entity, "K", node, node?.Key);

            if (resultRole)
            {
                foreach (var keyPrefix in new[] { "O", "S", "T" })
                {
                    Copy(entity, keyPrefix, node, node?.Key);
                }

                var edge = definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge);
                Copy(entity, "E", edge, edge?.Key);

                if (entity.GetTableName() is not null)
                {
                    foreach (var property in entity.GetProperties())
                    {
                        ApplyInstalledStagingPolicy(property);
                    }
                }
            }
        }

        private void ApplyOperationalProperty(
            IConventionProperty property,
            bool resultRole,
            bool observed
        )
        {
            var mapping = _mappings.FindMapping(property.ClrType)
                ?? throw Unsupported("A private operational field has no standalone native mapping.");

            var mutable = (IMutableProperty)property;

            // WHY: Operational properties keep the private logical primitive contract.
            // Native transport conversion belongs to the trusted standalone TypeMapping;
            // copying it onto the property makes it indistinguishable from a Host codec.
            mutable.SetValueConverter((ValueConverter?)null);
            mutable.SetProviderClrType(
                resultRole && property.ClrType.IsEnum
                    ? Enum.GetUnderlyingType(property.ClrType)
                    : property.ClrType);

            mutable.SetColumnType(mapping.StoreType);
            mutable.SetMaxLength(mapping.Size);
            mutable.SetPrecision(mapping.Precision);
            mutable.SetScale(mapping.Scale);
            mutable.SetIsUnicode(mapping.IsUnicode);
            mutable.SetIsFixedLength(mapping.IsFixedLength);

            // WHY: A model-level DefaultTypeMapping must not remap this private primitive on demand.
            mutable.SetTypeMapping(mapping);

            if (observed)
            {
                ApplyInstalledStagingPolicy(property);
            }
        }

        private void ApplyAddressFacets(
            IConventionModel model,
            GraphBoundDefinition definition,
            string prefix
        )
        {
            // WHY: ProcessModelFinalizing checks definition.Sources in stored order and stops at the first
            // invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
            {
                var source = definition.Sources[sourceIndex];

                if (source.EntityType.FindPrimaryKey() is null
                    || StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table) is not { } table)
                {
                    continue;
                }

                var names = new[]
                {
                    prefix + ":Address:" + GraphWorksetDescriptor.Name(source.EntityType.Name),
                    GraphWorksetDescriptor.ObservedRowName(prefix, source.Path),
                };

                foreach (var name in names)
                {
                    if (model.FindEntityType(name) is not { } address)
                    {
                        continue;
                    }

                    if (address.GetTableName() is { Length: > 64 })
                    {
                        throw Unsupported("An installed observed physical table name exceeds the native limit.");
                    }

                    var layout = name == names[0]
                        ? GraphWorksetDescriptor.NativeReadLayout(definition, source)
                        : GraphWorksetDescriptor.AddressLayout(definition, source);

                    // WHY: Copy each source field's facets into its matching address or observed carrier before
                    // applying staging policy.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var fieldIndex = 0; fieldIndex < layout.Count; fieldIndex++)
                    {
                        var field = layout[fieldIndex];

                        var facts = _native
                            .CaptureProperty(source.EntityType, field.Origin)
                            .Single(fact =>
                                fact.TableName == table.Name && fact.Schema == table.Schema);

                        var target = address.FindProperty(field.Alias)!;
                        MySqlGraphCopiedColumnFacets.Apply(target, facts);

                        if (address.GetTableName() is not null)
                        {
                            ApplyInstalledStagingPolicy(target);
                        }
                    }
                }
            }
        }

        private void ApplyInstalledStagingPolicy(
            IConventionProperty property
        )
        {
            var mapping = _mappings.FindMapping((IProperty)property)
                ?? throw Unsupported(
                    "An installed staging field lost its native mapping: "
                    + property.DeclaringType.Name
                    + "."
                    + property.Name
                    + ".");

            var mutable = (IMutableProperty)property;
            mutable.RemoveAnnotation(RelationalAnnotationNames.DefaultValue);
            mutable.SetComputedColumnSql(null);
            mutable.SetDefaultValueSql(MySqlGraphStageColumnPolicy.RequiredDefaultSql(mapping, property.IsNullable));
            mutable.ValueGenerated = ValueGenerated.Never;
        }

        private void Copy(
            IConventionEntityType destination,
            string prefix,
            GraphBoundSource? source,
            GraphBoundKey? key
        )
        {
            if (source is null
                || key is null)
            {
                return;
            }

            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    Copy(
                        destination,
                        prefix + index.ToString(CultureInfo.InvariantCulture),
                        source,
                        Array.AsReadOnly<IConventionProperty>([property]),
                        false);
                }
            }
        }

        private void Copy(
            IConventionEntityType destination,
            string prefix,
            GraphBoundSource? source,
            ReadOnlyCollection<IConventionProperty>? properties,
            bool indexed = true
        )
        {
            if (source is null
                || properties is null)
            {
                return;
            }

            var table = StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table);

            if (table is null)
            {
                return;
            }

            for (var index = 0; index < properties.Count; index++)
            {
                var property = properties[index];
                var target = destination.FindProperty(
                    indexed
                        ? prefix + index.ToString(CultureInfo.InvariantCulture)
                        : prefix);

                if (target is null)
                {
                    continue;
                }

                var facts = _native
                    .CaptureProperty(source.EntityType, property)
                    .Single(fact =>
                        fact.TableName == table.Value.Name && fact.Schema == table.Value.Schema);

                MySqlGraphCopiedColumnFacets.Apply(target, facts);
            }
        }
    }
}
