namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalModelPolicy
{
    /// <inheritdoc />
    public GraphProviderModelFacts Capture(
        GraphBoundDefinition definition
    ) => CaptureEntities(
        definition
            .Sources
            .Select(source => source.EntityType)
            .Concat(
                definition
                    .HostReadProofs
                    .SelectMany(proof => proof.Dependencies)
                    .Select(dependency => dependency.EntityType))
            .Concat(
                definition.HostReadProofs.Count == 0
                    ? Enumerable.Empty<IConventionEntityType>()
                    : GraphModelFactSelection
                        .SelectedProperties(definition)
                        .Select(property => property.DeclaringType)
                        .OfType<IConventionEntityType>())
            .Concat(GraphWorksetDescriptor.InstalledObservedEntitiesFor(definition))
            .Concat(GraphWorksetDescriptor.InstalledResultStorageEntitiesFor(definition))
            .Concat(GraphIndexOwnership.ProofEntities(definition))
            .Concat(definition.Adjacency?.Tables.Values ?? Enumerable.Empty<IConventionEntityType>())
            .Distinct()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),

        // WHY: Ordinary capture and compiled validation consume the same complete selected
        // physical addresses, including independent node/instance PKs and propagated endpoint FKs.
        GraphModelFactSelection.SelectedProperties(definition),
        TimePrecision(definition),
        NeedsFixedAddress(definition)
            ? FixedAddress(definition)
            : null,
        ProjectionFacts(
            definition
                .Sources
                .SelectMany(source => source.Roles)
                .Where(role => role.Kind == GraphRoleKind.EntityProjection)
                .Select(role => role.Navigation)
                .OfType<IConventionNavigation>()));

    /// <inheritdoc />
    public string Fingerprint(
        GraphModelDescriptor descriptor
    )
    {
        var model = (descriptor.Sources.Count == 0
                ? null
                : descriptor.Sources[0].Metadata.Model)
            ?? throw Unsupported("A native model fingerprint requires the captured source model.");

        var selected = GraphModelFactSelection.SelectedProperties(descriptor);
        var entities = GraphModelFingerprint.Entities(descriptor, model, selected);
        var facts = CaptureEntities(
            entities,
            selected,
            descriptor.NativeFacts?.TimePrecision ?? DefaultTimePrecision,
            descriptor.NativeFacts?.FixedInstanceKey,
            ProjectionFacts(
                descriptor
                    .Sources
                    .SelectMany(source => source
                        .Roles
                        .Where(role => role is { Kind: GraphRoleKind.EntityProjection, NavigationName: not null })
                        .Select(role => role.NavigationName is { } name
                            ? source.Metadata.FindNavigation(name)
                            : null))
                    .OfType<IConventionNavigation>()));

        var builder = new StringBuilder();
        AppendProperties(builder, model, facts, selected.ToHashSet());
        GraphModelFingerprint.AppendIndexes(builder, facts);
        GraphModelFingerprint.Add(
            builder,
            facts.RequiresAccessPathQualification.ToString(CultureInfo.InvariantCulture));

        GraphModelFingerprint.AppendChecks(builder, entities);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private void AppendProperties(
        StringBuilder builder,
        IReadOnlyModel model,
        GraphProviderModelFacts facts,
        HashSet<IReadOnlyProperty> selectedSet
    )
    {
        foreach (var property in facts
            .Properties
            .OrderBy(property => property.EntityName, StringComparer.Ordinal)
            .ThenBy(property => property.PropertyName, StringComparer.Ordinal)
            .ThenBy(property => property.Schema, StringComparer.Ordinal)
            .ThenBy(property => property.TableName, StringComparer.Ordinal))
        {
            GraphModelFingerprint.Add(builder, property.EntityName);
            GraphModelFingerprint.Add(builder, property.PropertyName);
            GraphModelFingerprint.Add(builder, property.Schema);
            GraphModelFingerprint.Add(builder, property.TableName);
            GraphModelFingerprint.Add(builder, property.ColumnName);
            GraphModelFingerprint.Add(builder, property.ColumnType);
            GraphModelFingerprint.Add(builder, property.Collation);
            GraphModelFingerprint.Add(builder, property.CharacterSet?.AnnotationName);
            GraphModelFingerprint.Add(builder, property.CharacterSet?.Value);
            GraphModelFingerprint.Add(builder, property.ProviderClrType?.AssemblyQualifiedName);
            GraphModelFingerprint.Add(builder, property.IsNullable.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.MaxLength?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Precision?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Scale?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Unicode?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.ExpectedStagingDefaultSql);
            var metadata = model
                    .FindEntityType(property.EntityName)
                    ?.FindProperty(property.PropertyName)
                ?? throw Unsupported("A consumed native graph property was removed after capture.");

            var mapping = Mapping((IConventionProperty)metadata);
            GraphModelFingerprint.Add(
                builder,
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertToProviderExpression.ToString()
                    : null);

            GraphModelFingerprint.Add(
                builder,
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertFromProviderExpression.ToString()
                    : null);
        }
    }

    private GraphProviderModelFacts CaptureEntities(
        IConventionEntityType[] entities,
        IReadOnlyList<IReadOnlyProperty> selectedProperties,
        GraphTimePrecision precision,
        GraphNativeValueFacts? fixedAddress,
        IReadOnlyList<GraphNativePropertyFacts>? projectionFacts = null
    )
    {
        List<GraphNativePropertyFacts> properties = [];
        List<GraphNativeIndexFacts> indexes = [];
        var selected = selectedProperties.ToHashSet();
        var conditional = false;

        foreach (var entity in entities)
        {
            conditional |= PhysicalTables(entity) is { Count: 0 };

            var candidates = entity
                .GetIndexes()
                .Where(index => index.Properties.Count > 0
                    && selected.Contains(index.Properties[0]))
                .ToArray();

            var keys = entity
                .GetKeys()
                .Where(key => key.Properties.Count > 0
                    && selected.Contains(key.Properties[0]))
                .ToArray();

            var physical = new HashSet<IReadOnlyProperty>(selected);
            physical.UnionWith(candidates.SelectMany(index => index.Properties));
            physical.UnionWith(keys.SelectMany(key => key.Properties));

            foreach (var property in entity
                .GetProperties()
                .Where(physical.Contains))
            {
                properties.AddRange(CaptureProperty(entity, property));
            }

            // WHY: Append native index facts in the captured metadata order before capturing principal keys.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var index in candidates)
            {
                indexes.Add(
                    CaptureIndex(
                        entity,
                        GraphIndexOwnership.IndexFactName(entity, index),
                        index.Properties,
                        index.GetAnnotations(),
                        index.IsUnique,
                        index.IsDescending,
                        index.GetFilter(),
                        false));
            }

            // WHY: Append principal-key facts after the native indexes in the captured metadata order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var key in keys)
            {
                indexes.Add(
                    CaptureIndex(
                        entity,
                        GraphIndexOwnership.KeyFactName(entity, key),
                        key.Properties,
                        key.GetAnnotations(),
                        true,
                        null,
                        null,
                        true));
            }
        }

        return new GraphProviderModelFacts(
            ProviderName,
            precision,
            properties
                .Concat(projectionFacts ?? [])
                .Distinct()
                .ToArray(),
            indexes
                .Distinct()
                .ToArray(),
            fixedAddress,
            conditional);
    }

    /// <summary>Captures mapped columns while leaving an unknown native collation explicitly unknown.</summary>
    internal IEnumerable<GraphNativePropertyFacts> CaptureProperty(
        IConventionEntityType entity,
        IConventionProperty property
    )
    {
        var mapping = Mapping(property);
        var providerType = mapping.Converter?.ProviderClrType ?? mapping.ClrType;

        foreach (var table in PhysicalTables(entity))
        {
            if (property.GetColumnName(table) is not { } column)
            {
                continue;
            }

            yield return new GraphNativePropertyFacts(
                property.DeclaringType.Name,
                property.Name,
                table.Name,
                table.Schema,
                column,
                mapping.StoreType,
                providerType == typeof(string)
                    ? property.GetCollation(table) ?? entity.Model.GetCollation()
                    : null,
                providerType,
                property.IsColumnNullable(table),
                property.GetMaxLength() ?? mapping.Size,
                property.GetPrecision() ?? mapping.Precision,
                property.GetScale() ?? mapping.Scale,
                property.IsUnicode() ?? mapping.IsUnicode)
            {
                SelectedValueConverter = mapping.Converter,
            };
        }
    }

    /// <summary>Qualifies native access methods and options without changing common index meaning.</summary>
    protected virtual GraphNativeIndexFacts CaptureIndex(
        IConventionEntityType entity,
        string name,
        IReadOnlyList<IConventionProperty> properties,
        IEnumerable<IAnnotation> annotations,
        bool unique,
        IReadOnlyList<bool>? descending,
        string? filter,
        bool principal
    ) => new(
        entity.Name,
        name,
        true,
        false,
        filter is not null,
        filter is not null
            ? "A filtered index does not establish the complete graph access domain."
            : null)
    {
        IsPrincipalKey = principal,
        IsUnique = unique,
        Properties = Array.AsReadOnly(
            properties
                .Select(property => property.Name)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()),
        Descending = descending is null
            ? null

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            : Array.AsReadOnly(descending.ToArray()),
        Filter = filter,
    };

    private GraphNativePropertyFacts[] ProjectionFacts(
        IEnumerable<IConventionNavigation> navigations
    )
    {
        List<GraphNativePropertyFacts> properties = [];

        foreach (var foreign in navigations
            .Select(navigation => navigation.ForeignKey)
            .Distinct())
        {
            // WHY: Use indexed traversal of the property list to capture foreign-key projection facets in their native
            // coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreign.Properties.Count; propertyIndex++)
            {
                var property = foreign.Properties[propertyIndex];

                properties.AddRange(CaptureProperty(foreign.DeclaringEntityType, property));
            }

            // WHY: Use indexed traversal of the property list to capture foreign-key projection facets in their native
            // coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreign.PrincipalKey.Properties.Count; propertyIndex++)
            {
                var property = foreign.PrincipalKey.Properties[propertyIndex];

                properties.AddRange(CaptureProperty(foreign.PrincipalEntityType, property));
            }
        }

        return properties
            .Distinct()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
