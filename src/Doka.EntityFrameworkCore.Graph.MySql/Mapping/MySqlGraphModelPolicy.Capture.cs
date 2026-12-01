namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    public GraphNativeValueFacts CaptureLiteral(
        GraphConstantValue literal
    )
    {
        if (!GraphKeyExpressionShape.IsLiteral(Expression.Constant(literal.Value, literal.ValueType)))
        {
            throw Unsupported("A virtual canonical component must be a closed immutable native scalar.");
        }

        var mapping = _typeMappings.FindMapping(literal.ValueType)
            ?? throw Unsupported("A virtual canonical component has no qualified native scalar mapping.");

        if (mapping.Converter is { } converter)
        {
            GraphModelValidator.ValidateSelectedConverter(converter);
        }

        return new GraphNativeValueFacts(
            mapping.StoreType,
            mapping.Converter?.ProviderClrType ?? mapping.ClrType,
            mapping.Size,
            mapping.Precision,
            mapping.Scale,
            mapping.IsUnicode,
            null,
            mapping.Converter)
        {
            Mapping = mapping,
        };
    }

    /// <summary>Joins actual native coordinate mappings without narrowing a branch's value domain.</summary>
    public GraphNativeValueFacts CaptureAddressFamily(
        IReadOnlyList<GraphBoundKeyComponent> members
    )
    {
        if (members.Count == 0)
        {
            throw Unsupported("A native address family requires at least one actual coordinate.");
        }

        var mappings = CaptureAddressMappings(members, out var collation, out var characterSet);

        // WHY: Only an equivalent cloning prototype is ordered; the join still consumes every member.
        var prototype = mappings
            .OrderBy(mapping => mapping.StoreType, StringComparer.Ordinal)
            .First();

        var providerType = prototype.Converter?.ProviderClrType ?? prototype.ClrType;
        ValidateAddressMappings(members, mappings, prototype, providerType);
        var (joined, size, precision, scale) = JoinAddressMappings(
            mappings,
            prototype,
            providerType,
            collation,
            characterSet);

        // WHY: Physical storage determines character metadata: CLR char is text, while a native
        // UUID can use string transport without accepting CHARACTER SET or COLLATE attributes.
        return new GraphNativeValueFacts(
            joined.StoreType,
            providerType,
            size,
            precision,
            scale,
            mappings.Any(mapping => mapping.IsUnicode),
            HasCharacterStorage(joined)
                ? collation
                : null,
            joined.Converter)
        {
            IsColumnTypeConfigured = true,
            CharacterSet = HasCharacterStorage(joined)
                ? characterSet
                : null,
            Mapping = joined,
        };
    }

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
                .OfType<IConventionNavigation>()),
        GraphWorksetDescriptor
            .InstalledObservedEntitiesFor(definition)
            .Concat(GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))
            .SelectMany(entity => entity.GetProperties())
            .ToHashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance));

    public GraphNativeValueFacts CaptureFixedAddress(
        IConventionProperty property
    )
    {
        if (property.DeclaringType is not IConventionEntityType entity)
        {
            throw Unsupported("A private graph address must belong to its actual mapped proof entity.");
        }

        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var columns = CaptureProperty(entity, property)
            .ToArray();

        if (columns.Length != 1)
        {
            throw Unsupported("A private graph address requires one explicit native column mapping.");
        }

        var column = columns[0];

        return new GraphNativeValueFacts(
            mapping.StoreType,
            mapping.Converter?.ProviderClrType ?? mapping.ClrType,
            column.MaxLength,
            column.Precision,
            column.Scale,
            column.Unicode,
            column.Collation,
            mapping.Converter)
        {
            IsColumnTypeConfigured = property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value is string,
            CharacterSet = column.CharacterSet,

            // WHY: Initial model capture precedes EF's published property mapping. Retain the
            // already qualified native mapping for the fixed domain's actual key comparer.
            Mapping = mapping,
        };
    }

    private GraphProviderModelFacts CaptureEntities(
        IConventionEntityType[] entities,
        IReadOnlyList<IReadOnlyProperty> selectedProperties,
        GraphTimePrecision timePrecision,
        GraphNativeValueFacts? fixedAddress,
        IReadOnlyList<GraphNativePropertyFacts>? projectionFacts = null,
        HashSet<IReadOnlyProperty>? stagedProperties = null
    )
    {
        List<GraphNativePropertyFacts> properties = [];

        List<GraphNativeIndexFacts> indexes = [];
        var requiresQualification = false;
        var selected = selectedProperties.ToHashSet();

        foreach (var entity in entities)
        {
            var tables = MySqlGraphIdentityFacts
                .PhysicalTables(entity)
                .ToArray();

            requiresQualification |= tables.Length == 0
                || tables.Any(table =>
                    !MySqlGraphIdentityFacts.IsInnoDb(entity.Model, table));

            // WHY: Candidate suffix columns are physical width facts, not another seed for index selection.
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
                properties.AddRange(
                    CapturePropertyCore(
                        entity,
                        property,
                        stagedProperties?.Contains(property) is true));
            }

            // WHY: CaptureEntities appends candidates entries directly in their existing traversal order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var index in candidates)
            {
                indexes.Add(
                    MySqlGraphIdentityFacts.Index(
                        entity,
                        GraphIndexOwnership.IndexFactName(entity, index),
                        index.Properties,
                        index.GetAnnotations(),
                        _typeMappings,
                        index.IsUnique,
                        index.IsDescending,
                        false));
            }

            // WHY: CaptureEntities appends keys entries directly in their existing traversal order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var key in keys)
            {
                indexes.Add(
                    MySqlGraphIdentityFacts.Index(
                        entity,
                        GraphIndexOwnership.KeyFactName(entity, key),
                        key.Properties,
                        key.GetAnnotations(),
                        _typeMappings,
                        true,
                        null,
                        true));
            }
        }

        // WHY: Unknown native table inputs remain conditional; the planner qualifies only its required tuples.
        return new GraphProviderModelFacts(
            ProviderName,
            timePrecision,
            properties
                .Concat(projectionFacts ?? [])
                .Distinct()
                .ToArray(),
            indexes
                .Distinct()
                .ToArray(),
            fixedAddress,
            requiresQualification);
    }

    private GraphNativePropertyFacts[] ProjectionFacts(
        IEnumerable<IConventionNavigation> navigations
    )
    {
        List<GraphNativePropertyFacts> columns = [];

        foreach (var foreignKey in navigations
            .Select(navigation => navigation.ForeignKey)
            .Distinct())
        {
            // WHY: Collect dependent foreign-key facets in declared property order before collecting principal
            // facets.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreignKey.Properties.Count; propertyIndex++)
            {
                var property = foreignKey.Properties[propertyIndex];

                columns.AddRange(CaptureProperty(foreignKey.DeclaringEntityType, property));
            }

            // WHY: Append principal-key facets in their declared property order after the dependent facets.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < foreignKey.PrincipalKey.Properties.Count; propertyIndex++)
            {
                var property = foreignKey.PrincipalKey.Properties[propertyIndex];

                columns.AddRange(CaptureProperty(foreignKey.PrincipalEntityType, property));
            }
        }

        return columns
            .Distinct()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private GraphNativeValueFacts? FixedAddress(
        GraphBoundDefinition definition
    ) => GraphIndexOwnership
        .ProofEntities(definition)
        .Select(entity => entity.FindProperty("GraphAddress0"))
        .OfType<IConventionProperty>()
        .FirstOrDefault(property => property.ClrType == definition.GraphKeyType) is { } address
        ? CaptureFixedAddress(address)
        : null;

    private static bool NeedsFixedAddress(
        GraphBoundDefinition definition
    ) => definition.FixedInstanceKey is not null
        && (definition.PrivateInstanceProofs is not null
            || definition.Sources.Any(source => source.PrivateProofs is not null));
}
